using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MobileCRM.DTOs.Connections;
using MobileCRM.DTOs.Organizations;
using MobileCRM.DTOs.Trading;
using MobileCRM.Models;
using MobileCRM.Repositories;
using MobileCRM.Services.Connections;

namespace MobileCRM.Services.Trading;

public class TradingErpService : ITradingErpService
{
    private readonly IConnectionRepository _connections;
    private readonly IOrganizationRepository _orgRepo;
    private readonly IOpportunityRepository _opportunities;
    private readonly IPersonRepository _people;
    private readonly ITradingCustomerLinkRepository _links;
    private readonly IConnectionCrypto _crypto;
    private readonly IHttpClientFactory _httpFactory;
    private readonly ILogger<TradingErpService> _log;

    public TradingErpService(
        IConnectionRepository connections,
        IOrganizationRepository orgRepo,
        IOpportunityRepository opportunities,
        IPersonRepository people,
        ITradingCustomerLinkRepository links,
        IConnectionCrypto crypto,
        IHttpClientFactory httpFactory,
        ILogger<TradingErpService> log)
    {
        _connections = connections;
        _orgRepo = orgRepo;
        _opportunities = opportunities;
        _people = people;
        _links = links;
        _crypto = crypto;
        _httpFactory = httpFactory;
        _log = log;
    }

    private HttpClient Client() => _httpFactory.CreateClient("TradingErp");

    // ───────── status / connect / disconnect ─────────

    public async Task<TradingStatusResponse> GetStatusAsync(int organizationId, CancellationToken ct)
    {
        var connection = await _connections.GetActiveTradingConnectionAsync(organizationId, ct);
        var isGeneral = await IsGeneralAsync(organizationId);
        if (!isGeneral)
            return new TradingStatusResponse { IsEnabled = false, HasConnection = connection is not null, DisabledReason = "not_general", Host = HostOf(connection?.RemoteFunctionsUrl) };
        if (connection is null)
            return new TradingStatusResponse { IsEnabled = false, HasConnection = false, DisabledReason = "no_connection" };

        int.TryParse(connection.RemoteOrgId, out var boundCompanyId);
        return new TradingStatusResponse
        {
            IsEnabled = true,
            HasConnection = true,
            Host = HostOf(connection.RemoteFunctionsUrl),
            CompanyId = boundCompanyId > 0 ? boundCompanyId : null,
            CompanyName = connection.RemoteName,
            DisabledReason = null,
        };
    }

    public async Task ConnectAsync(int organizationId, int userId, ConnectTradingRequest request, CancellationToken ct)
    {
        if (!await IsGeneralAsync(organizationId))
            throw new InvalidOperationException("The Trading connection is only available for GENERAL organizations.");

        // The connectionCRM token carries everything: URL, bound company, key.
        var (rawUrl, companyId, companyName, key) = DecodeToken(request.ConnectionToken);
        var baseUrl = NormalizeBaseUrl(rawUrl);

        // Verify the credentials with a cheap read before persisting anything.
        var (ok, error) = await VerifyAsync(baseUrl, key, ct);
        if (!ok)
            throw new InvalidOperationException($"Could not reach the General Trading ERP with that connection token: {error}");

        // One active GENTRADE connection per org — revoke any existing before adding.
        var existing = await _connections.GetActiveTradingConnectionAsync(organizationId, ct);
        var now = DateTime.UtcNow;
        if (existing is not null)
        {
            existing.Status = ConnectionStatuses.Revoked;
            existing.RevokedAtUtc = now;
            existing.OutboundKeyCiphertext = null;
            existing.UpdatedAtUtc = now;
            await _connections.SaveAsync(ct);
        }

        var connection = new OrganizationConnection
        {
            OrganizationId = organizationId,
            RemoteSystem = RemoteSystems.GenTrade,
            RemoteOrgId = companyId.ToString(),        // the bound ERP company
            RemoteName = string.IsNullOrWhiteSpace(companyName) ? $"Company {companyId}" : companyName!.Trim(),
            RemoteFunctionsUrl = baseUrl,
            Status = ConnectionStatuses.Active,       // no handshake — active on connect
            Direction = ConnectionDirections.Outbound,
            OutboundKeyCiphertext = _crypto.Protect(key),
            ActivatedAtUtc = now,
            CreatedByUserId = userId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        await _connections.AddAsync(connection, ct);
        await _connections.AddEventAsync(new ConnectionEvent
        {
            OrganizationConnectionId = connection.Id,
            Direction = ConnectionDirections.Outbound,
            EventType = "gentrade_connected",
            StatusCode = 200,
            Message = HostOf(baseUrl),
            CreatedAtUtc = now,
        }, ct);
    }

    public async Task DisconnectAsync(int organizationId, CancellationToken ct)
    {
        var connection = await _connections.GetActiveTradingConnectionAsync(organizationId, ct)
            ?? throw new KeyNotFoundException("No active Trading connection to disconnect.");
        var now = DateTime.UtcNow;
        connection.Status = ConnectionStatuses.Revoked;
        connection.RevokedAtUtc = now;
        connection.OutboundKeyCiphertext = null;   // burn the key
        connection.UpdatedAtUtc = now;
        await _connections.SaveAsync(ct);
        await _connections.AddEventAsync(new ConnectionEvent
        {
            OrganizationConnectionId = connection.Id,
            Direction = ConnectionDirections.Outbound,
            EventType = "gentrade_disconnected",
            StatusCode = 200,
            CreatedAtUtc = now,
        }, ct);
    }

    // ───────── reads ─────────

    public async Task<string> GetCompaniesRawAsync(int organizationId, CancellationToken ct)
    {
        var conn = await EnsureEnabledAsync(organizationId, ct)
            ?? throw new InvalidOperationException(
                "This organization has no active General Trading ERP connection to read companies with.");
        var (baseUrl, key, _) = conn;

        // No companyId filter on purpose — this endpoint exists to DISCOVER the ids.
        using var doc = await GetJsonAsync(baseUrl, key, "companies?select=*&order=id.asc", ct);
        return doc.RootElement.GetRawText();
    }

    public async Task<string> ProbeCompanyRawAsync(int organizationId, int candidateCompanyId, CancellationToken ct)
    {
        var conn = await EnsureEnabledAsync(organizationId, ct)
            ?? throw new InvalidOperationException(
                "This organization has no active General Trading ERP connection to probe with.");
        var (baseUrl, key, _) = conn;

        // Diagnostic only: which key space do the CHILD tables use — companies.id or
        // companies.companyId? Read a few rows from each under the candidate id.
        using var customers = await GetJsonAsync(baseUrl, key,
            $"customers?companyId=eq.{candidateCompanyId}&select=id,fullname&limit=5", ct);
        using var branches = await GetJsonAsync(baseUrl, key,
            $"accounting_branches?companyId=eq.{candidateCompanyId}&select=id,name&limit=5", ct);
        using var items = await GetJsonAsync(baseUrl, key,
            $"inventory_items?companyId=eq.{candidateCompanyId}&select=id,itemName&limit=5", ct);

        // Definitive: ask PostgREST to embed the customers' PARENT company row. The FK
        // resolves to whichever company actually owns them, which settles whether the
        // child column points at companies.id or companies.companyId.
        string parent;
        try
        {
            using var embed = await GetJsonAsync(baseUrl, key,
                $"customers?companyId=eq.{candidateCompanyId}&select=id,companies(id,fullname,shortName,companyId)&limit=2", ct);
            parent = embed.RootElement.GetRawText();
        }
        catch (Exception ex)
        {
            parent = JsonSerializer.Serialize(new { embedFailed = Trim(ex.Message) });
        }

        return $"{{\"candidate\":{candidateCompanyId}," +
               $"\"parent\":{parent}," +
               $"\"customers\":{customers.RootElement.GetRawText()}," +
               $"\"branches\":{branches.RootElement.GetRawText()}," +
               $"\"items\":{items.RootElement.GetRawText()}}}";
    }

    public async Task<List<TradingBranchDto>> GetBranchesAsync(int organizationId, CancellationToken ct)
    {
        var conn = await EnsureEnabledAsync(organizationId, ct);
        if (conn is null) return new();
        var (baseUrl, key, companyId) = conn.Value;

        using var doc = await GetJsonAsync(baseUrl, key,
            $"accounting_branches?companyId=eq.{companyId}&isActive=eq.true&select=id,companyId,name&order=name.asc", ct);
        return doc.RootElement.EnumerateArray().Select(e => new TradingBranchDto
        {
            Id = GetInt(e, "id"),
            CompanyId = GetInt(e, "companyId"),
            Name = GetString(e, "name"),
        }).ToList();
    }

    public async Task<List<TradingInventoryItemDto>> GetInventoryAsync(
        int organizationId, int branchId, string? search, int page, int pageSize, CancellationToken ct)
    {
        var conn = await EnsureEnabledAsync(organizationId, ct);
        if (conn is null) return new();
        var (baseUrl, key, companyId) = conn.Value;

        if (page < 1) page = 1;
        pageSize = Math.Clamp(pageSize, 1, 100);
        var offset = (page - 1) * pageSize;

        var query = new StringBuilder(
            $"inventory_items?companyId=eq.{companyId}&isActive=eq.true" +
            "&select=id,itemCode,itemName,umDisplayName,sellingPrice&order=itemName.asc" +
            $"&limit={pageSize}&offset={offset}");
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = Uri.EscapeDataString(search.Trim());
            query.Append($"&or=(itemName.ilike.*{term}*,itemCode.ilike.*{term}*)");
        }

        // Branch-specific price overrides (sparse). Resolve: branch price → item selling price → 0.
        var branchPrices = await GetBranchPricesAsync(baseUrl, key, branchId, ct);

        using var doc = await GetJsonAsync(baseUrl, key, query.ToString(), ct);
        return doc.RootElement.EnumerateArray().Select(e =>
        {
            var id = GetLong(e, "id");
            var price = branchPrices.TryGetValue(id, out var bp) ? bp
                      : GetDecimalOrNull(e, "sellingPrice") ?? 0m;
            return new TradingInventoryItemDto
            {
                Id = id,
                ItemCode = GetString(e, "itemCode"),
                ItemName = GetString(e, "itemName"),
                Uom = GetString(e, "umDisplayName"),
                UnitPrice = price,
            };
        }).ToList();
    }

    private async Task<Dictionary<long, decimal>> GetBranchPricesAsync(string baseUrl, string key, int branchId, CancellationToken ct)
    {
        var map = new Dictionary<long, decimal>();
        using var doc = await GetJsonAsync(baseUrl, key,
            $"inventory_branch_prices?branchId=eq.{branchId}&select=inventoryItemId,sellingPrice", ct);
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var itemId = GetLong(e, "inventoryItemId");
            var price = GetDecimalOrNull(e, "sellingPrice");
            if (price.HasValue) map[itemId] = price.Value;
        }
        return map;
    }

    // ───────── write (RPC push) ─────────

    public async Task<CreateSalesOrderResponse> CreateSalesOrderAsync(
        int organizationId, string preparedBy, CreateSalesOrderRequest request, CancellationToken ct)
    {
        if (!await IsGeneralAsync(organizationId))
            throw new InvalidOperationException("Sales orders can only be pushed from GENERAL organizations.");
        var connection = await _connections.GetActiveTradingConnectionAsync(organizationId, ct)
            ?? throw new InvalidOperationException("No active Trading connection. Connect to the General Trading ERP first.");
        if (string.IsNullOrEmpty(connection.OutboundKeyCiphertext))
            throw new InvalidOperationException("This Trading connection has no stored key. Reconnect the ERP.");

        if (request.Lines is null || request.Lines.Count == 0)
            throw new InvalidOperationException("A sales order needs at least one line item.");

        // Company is fixed by the connection (from the connectionCRM token) — never
        // trust a client-supplied company id.
        if (!int.TryParse(connection.RemoteOrgId, out var companyId) || companyId <= 0)
            throw new InvalidOperationException("This Trading connection has no company bound. Reconnect the ERP.");

        var key = _crypto.Unprotect(connection.OutboundKeyCiphertext);

        // Resolve the ERP customer from the contact's link — the source of truth.
        // When a contact is supplied it MUST be linked; otherwise fall back to the
        // legacy free-text customer fields on the request. See Skills/contactcustomerlink.md.
        long? customerId = request.CustomerId;
        string? customerName = request.CustomerName;
        if (request.PersonId.HasValue)
        {
            var link = await _links.GetByPersonAsync(organizationId, companyId, request.PersonId.Value, ct)
                ?? throw new InvalidOperationException(
                    "This contact is not linked to an ERP customer yet. Link it (or create the customer in the ERP) before creating a sales order.");
            customerId = link.ErpCustomerId;
            customerName = link.ErpCustomerName ?? request.CustomerName;
        }

        // Build the jsonb payload the RPC expects. All numbers/dates are stringified —
        // the ERP function casts them. The ERP assigns id + soNo and computes totals.
        var payload = new Dictionary<string, object?>
        {
            ["companyId"] = companyId,
            ["branchId"] = request.BranchId,
            ["customerId"] = customerId,
            ["customerName"] = customerName,
            ["orderDate"] = request.OrderDate?.ToString("yyyy-MM-dd"),
            ["deliveryDate"] = request.DeliveryDate?.ToString("yyyy-MM-dd"),
            ["remarks"] = request.Remarks,
            ["salesAddress"] = request.SalesAddress,
            ["preparedBy"] = preparedBy,
            ["sourceRef"] = request.OpportunityId.HasValue ? $"CRM:{organizationId}:{request.OpportunityId}" : null,
            ["lines"] = request.Lines.Select(l => new Dictionary<string, object?>
            {
                ["inventoryItemId"] = l.InventoryItemId,
                ["itemCode"] = l.ItemCode,
                ["itemName"] = l.ItemName,
                ["uom"] = l.Uom,
                ["qty"] = l.Qty,
                ["unitPrice"] = l.UnitPrice,
            }).ToList(),
        };

        var body = JsonSerializer.Serialize(new { payload });
        var element = await RpcAsync(connection.RemoteFunctionsUrl, key, "crm_create_sales_order", body, ct);

        // Function returns jsonb; PostgREST returns it bare (object) — be defensive about array wrapping.
        var root = element.ValueKind == JsonValueKind.Array && element.GetArrayLength() > 0
            ? element[0] : element;

        var result = new CreateSalesOrderResponse
        {
            Id = GetLong(root, "id"),
            SoNo = GetString(root, "soNo"),
            GrandTotal = GetDecimalOrNull(root, "grandTotal") ?? 0m,
            Status = GetString(root, "status"),
        };
        _log.LogInformation("Pushed sales order {SoNo} (id {Id}) to Trading ERP for org {OrgId}",
            result.SoNo, result.Id, organizationId);

        // Best-effort stamp the deal with the latest SO for display. The order is
        // already created on the ERP, so a stamping failure must NOT fail the push.
        if (request.OpportunityId.HasValue)
        {
            try
            {
                var deal = await _opportunities.GetByIdAsync(request.OpportunityId.Value, organizationId);
                if (deal is not null)
                {
                    deal.TradingSalesOrderId = result.Id;
                    deal.TradingSalesOrderNo = result.SoNo;
                    deal.TradingSalesOrderAtUtc = DateTime.UtcNow;
                    deal.UpdatedAtUtc = DateTime.UtcNow;
                    await _opportunities.UpdateAsync(deal);
                }
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Sales order {SoNo} pushed but failed to stamp deal {DealId}",
                    result.SoNo, request.OpportunityId);
            }
        }

        return result;
    }

    // ───────── contact ↔ customer linking ─────────

    public async Task<List<TradingSalesOrderStatusDto>> GetSalesOrderStatusesAsync(
        int organizationId, IEnumerable<long> salesOrderIds, CancellationToken ct)
    {
        var ids = salesOrderIds.Where(i => i > 0).Distinct().ToList();
        if (ids.Count == 0) return new();

        var conn = await EnsureEnabledAsync(organizationId, ct);
        if (conn is null) return new();
        var (baseUrl, key, companyId) = conn.Value;

        // Batched to keep the `id=in.(…)` list well inside URL length limits.
        const int chunkSize = 50;
        var result = new List<TradingSalesOrderStatusDto>(ids.Count);

        for (var offset = 0; offset < ids.Count; offset += chunkSize)
        {
            var chunk = ids.Skip(offset).Take(chunkSize);
            // companyId is filtered as well as id: the bound company is the tenant
            // boundary on the ERP side, and a stale/foreign id must come back empty
            // rather than leak another company's order.
            var query =
                $"sales_orders?companyId=eq.{companyId}" +
                $"&id=in.({string.Join(',', chunk)})" +
                "&select=id,soNo,status,grandTotal";

            using var doc = await GetJsonAsync(baseUrl, key, query, ct);
            result.AddRange(doc.RootElement.EnumerateArray().Select(e => new TradingSalesOrderStatusDto
            {
                Id = GetLong(e, "id"),
                SoNo = GetString(e, "soNo"),
                Status = GetString(e, "status"),
                GrandTotal = GetDecimalOrNull(e, "grandTotal"),
            }));
        }

        return result;
    }

    public async Task<List<TradingCustomerDto>> GetCustomersAsync(
        int organizationId, string? search, int page, int pageSize, CancellationToken ct)
    {
        var conn = await EnsureEnabledAsync(organizationId, ct);
        if (conn is null) return new();
        var (baseUrl, key, companyId) = conn.Value;

        if (page < 1) page = 1;
        pageSize = Math.Clamp(pageSize, 1, 100);
        var offset = (page - 1) * pageSize;

        var query = new StringBuilder(
            $"customers?companyId=eq.{companyId}&isActive=eq.true" +
            "&select=id,fullname,tin,mobileNumber,email,customerTypeName,creditHold,creditLimitAmount" +
            "&order=fullname.asc" +
            $"&limit={pageSize}&offset={offset}");
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = Uri.EscapeDataString(search.Trim());
            query.Append($"&or=(fullname.ilike.*{term}*,tin.ilike.*{term}*)");
        }

        using var doc = await GetJsonAsync(baseUrl, key, query.ToString(), ct);
        return doc.RootElement.EnumerateArray().Select(e => new TradingCustomerDto
        {
            Id = GetLong(e, "id"),
            Fullname = GetString(e, "fullname"),
            Tin = GetString(e, "tin"),
            MobileNumber = GetString(e, "mobileNumber"),
            Email = GetString(e, "email"),
            CustomerTypeName = GetString(e, "customerTypeName"),
            CreditHold = GetBool(e, "creditHold"),
            CreditLimitAmount = GetDecimalOrNull(e, "creditLimitAmount"),
        }).ToList();
    }

    public async Task<List<CustomerLinkResponse>> GetLinksAsync(
        int organizationId, string? search, int page, int pageSize, CancellationToken ct)
    {
        var conn = await EnsureEnabledAsync(organizationId, ct);
        if (conn is null) return new();
        var (_, _, companyId) = conn.Value;

        var (items, _) = await _links.GetPagedAsync(organizationId, companyId, search, page, pageSize, ct);
        return items.Select(l => MapLink(l, l.Person)).ToList();
    }

    public async Task<CustomerLinkResponse?> GetLinkByPersonAsync(int organizationId, Guid personId, CancellationToken ct)
    {
        var conn = await EnsureEnabledAsync(organizationId, ct);
        if (conn is null) return null;
        var (_, _, companyId) = conn.Value;

        var link = await _links.GetByPersonAsync(organizationId, companyId, personId, ct);
        return link is null ? null : MapLink(link, link.Person);
    }

    public async Task<CustomerLinkResponse> CreateLinkAsync(
        int organizationId, int userId, CreateCustomerLinkRequest request, CancellationToken ct)
    {
        if (!await IsGeneralAsync(organizationId))
            throw new InvalidOperationException("Customer links are only available for GENERAL organizations.");

        var connection = await _connections.GetActiveTradingConnectionAsync(organizationId, ct)
            ?? throw new InvalidOperationException("No active Trading connection. Connect to the General Trading ERP first.");
        if (string.IsNullOrEmpty(connection.OutboundKeyCiphertext))
            throw new InvalidOperationException("This Trading connection has no stored key. Reconnect the ERP.");
        if (!int.TryParse(connection.RemoteOrgId, out var companyId) || companyId <= 0)
            throw new InvalidOperationException("This Trading connection has no company bound. Reconnect the ERP.");

        // The contact must belong to this org.
        var person = await _people.GetByIdAsync(request.PersonId, organizationId)
            ?? throw new KeyNotFoundException("Contact not found.");

        // One active link per contact per ERP company.
        var existing = await _links.GetByPersonAsync(organizationId, companyId, request.PersonId, ct);
        if (existing is not null)
            throw new InvalidOperationException("This contact is already linked to an ERP customer. Unlink it first.");

        // Verify the ERP customer exists in the bound company (live read-back — never trust the client).
        var key = _crypto.Unprotect(connection.OutboundKeyCiphertext);
        using var doc = await GetJsonAsync(connection.RemoteFunctionsUrl, key,
            $"customers?companyId=eq.{companyId}&id=eq.{request.ErpCustomerId}&isActive=eq.true&select=id,fullname&limit=1", ct);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            throw new InvalidOperationException("That ERP customer was not found for the connected company.");
        var erpName = GetString(doc.RootElement[0], "fullname");

        var now = DateTime.UtcNow;
        var link = new TradingCustomerLink
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            PersonId = request.PersonId,
            ErpCompanyId = companyId,
            ErpCustomerId = request.ErpCustomerId,
            ErpCustomerName = erpName,
            OrganizationConnectionId = connection.Id,
            LinkedByUserId = userId,
            IsActive = true,
            LinkedAtUtc = now,
            UpdatedAtUtc = now,
        };
        await _links.AddAsync(link, ct);
        _log.LogInformation("Linked contact {PersonId} to ERP customer {CustomerId} (company {CompanyId}) for org {OrgId}",
            request.PersonId, request.ErpCustomerId, companyId, organizationId);
        return MapLink(link, person);
    }

    public async Task<CustomerLinkResponse> AutoCreateLinkAsync(
        int organizationId, int userId, string createdBy,
        AutoCreateCustomerLinkRequest request, CancellationToken ct)
    {
        if (!await IsGeneralAsync(organizationId))
            throw new InvalidOperationException("Customer links are only available for GENERAL organizations.");

        var connection = await _connections.GetActiveTradingConnectionAsync(organizationId, ct)
            ?? throw new InvalidOperationException("No active Trading connection. Connect to the General Trading ERP first.");
        if (string.IsNullOrEmpty(connection.OutboundKeyCiphertext))
            throw new InvalidOperationException("This Trading connection has no stored key. Reconnect the ERP.");
        if (!int.TryParse(connection.RemoteOrgId, out var companyId) || companyId <= 0)
            throw new InvalidOperationException("This Trading connection has no company bound. Reconnect the ERP.");

        var person = await _people.GetByIdAsync(request.PersonId, organizationId)
            ?? throw new KeyNotFoundException("Contact not found.");

        var existing = await _links.GetByPersonAsync(organizationId, companyId, request.PersonId, ct);
        if (existing is not null)
            throw new InvalidOperationException("This contact is already linked to an ERP customer. Unlink it first.");

        // ERP customers are usually organisations, so CompanyName wins over the person's name.
        var fullname = !string.IsNullOrWhiteSpace(person.CompanyName)
            ? person.CompanyName!.Trim()
            : $"{person.FirstName} {person.LastName}".Trim();
        if (string.IsNullOrWhiteSpace(fullname))
            throw new InvalidOperationException(
                "This contact has no company name and no first/last name — there is nothing to create the ERP customer from.");

        var key = _crypto.Unprotect(connection.OutboundKeyCiphertext);

        // Duplicate guard. An ERP insert is NOT reversible from the CRM, and two different
        // contacts sharing a company name would otherwise create two identical customers
        // (Skills/contactcustomerlink.md §2 "Dedup"). If the name already exists in the bound
        // company, link to that row instead of inserting a second one.
        long erpCustomerId;
        string? erpCustomerName;
        // Match case-INSENSITIVELY: the ERP stores "Edgecon Builders Inc." where the CRM has
        // "EDGECON BUILDERS INC.". An `eq.` match misses that and creates a duplicate.
        // `ilike` with no wildcards is case-insensitive equality; escape any the name carries
        // so they aren't treated as patterns.
        var dupPattern = fullname.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        using (var dup = await GetJsonAsync(connection.RemoteFunctionsUrl, key,
            $"customers?companyId=eq.{companyId}&isActive=eq.true" +
            $"&fullname=ilike.{Uri.EscapeDataString(dupPattern)}&select=id,fullname&limit=1", ct))
        {
            if (dup.RootElement.ValueKind == JsonValueKind.Array && dup.RootElement.GetArrayLength() > 0)
            {
                erpCustomerId = GetLong(dup.RootElement[0], "id");
                erpCustomerName = GetString(dup.RootElement[0], "fullname") ?? fullname;
                _log.LogInformation(
                    "Auto-create skipped for contact {PersonId}: ERP customer {CustomerId} already named '{Name}' in company {CompanyId} — linked to it instead",
                    request.PersonId, erpCustomerId, fullname, companyId);
            }
            else
            {
                (erpCustomerId, erpCustomerName) = await CreateErpCustomerAsync(
                    connection.RemoteFunctionsUrl, key, companyId, fullname, person, createdBy, ct);
                _log.LogInformation(
                    "Auto-created ERP customer {CustomerId} '{Name}' in company {CompanyId} from contact {PersonId}",
                    erpCustomerId, erpCustomerName, companyId, request.PersonId);
            }
        }

        var now = DateTime.UtcNow;
        var link = new TradingCustomerLink
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            PersonId = request.PersonId,
            ErpCompanyId = companyId,
            ErpCustomerId = erpCustomerId,
            ErpCustomerName = erpCustomerName,
            OrganizationConnectionId = connection.Id,
            LinkedByUserId = userId,
            IsActive = true,
            LinkedAtUtc = now,
            UpdatedAtUtc = now,
        };
        await _links.AddAsync(link, ct);
        return MapLink(link, person);
    }

    /// <summary>Inserts the ERP customer. Option A (the ERP's own RPC) with an Option B
    /// fallback — see Skills/contactcustomerlink.md §2.</summary>
    private async Task<(long id, string? name)> CreateErpCustomerAsync(
        string baseUrl, string key, int companyId, string fullname, Person person,
        string createdBy, CancellationToken ct)
    {
        // Person has no address and no TIN, so those stay null for ERP staff to fill in.
        // customerType/customerTypeName are inconsistent in the ERP data — left unset.
        var payload = new Dictionary<string, object?>
        {
            ["companyId"] = companyId,
            ["fullname"] = fullname,
            ["email"] = string.IsNullOrWhiteSpace(person.Email) ? null : person.Email!.Trim(),
            ["mobileNumber"] = string.IsNullOrWhiteSpace(person.Phone) ? null : person.Phone!.Trim(),
            ["telNumber"] = null,
            ["address"] = null,
            ["tin"] = null,
            ["isActive"] = true,
            ["creditHold"] = false,
            ["createdBy"] = $"CRM:{createdBy}",
        };

        // Option A — the ERP RPC, mirroring the sales-order push so the ERP owns its defaults.
        var (ok, element, status, body) = await TryPostAsync(
            baseUrl, key, "rpc/crm_create_customer",
            JsonSerializer.Serialize(new { payload }), null, ct);
        if (ok && element.HasValue)
        {
            var root = element.Value.ValueKind == JsonValueKind.Array && element.Value.GetArrayLength() > 0
                ? element.Value[0] : element.Value;
            var rpcId = GetLong(root, "id");
            if (rpcId > 0) return (rpcId, GetString(root, "fullname") ?? fullname);
        }

        // The RPC needs an ERP-owner install and may never have been done. PGRST202 / 404 is
        // "function not found" — only then fall back to Option B, the direct insert. Any other
        // failure is a real error and must not be retried as a second write.
        var notInstalled = status == 404 || body.Contains("PGRST202", StringComparison.Ordinal);
        if (!notInstalled)
            throw new InvalidOperationException($"ERP customer create failed ({status}): {Trim(body)}");

        _log.LogWarning("ERP RPC crm_create_customer is not installed — falling back to a direct customers insert.");
        var (ok2, element2, status2, body2) = await TryPostAsync(
            baseUrl, key, "customers",
            JsonSerializer.Serialize(new[] { payload }), "return=representation", ct);
        if (!ok2 || !element2.HasValue)
            throw new InvalidOperationException($"ERP customer create failed ({status2}): {Trim(body2)}");

        var inserted = element2.Value.ValueKind == JsonValueKind.Array && element2.Value.GetArrayLength() > 0
            ? element2.Value[0] : element2.Value;
        var id = GetLong(inserted, "id");
        if (id <= 0)
            throw new InvalidOperationException("The ERP accepted the customer insert but returned no id.");
        return (id, GetString(inserted, "fullname") ?? fullname);
    }

    /// <summary>POST that reports the status/body instead of throwing, so the caller can tell
    /// "RPC not installed" apart from a genuine failure without risking a second write.</summary>
    private async Task<(bool ok, JsonElement? element, int status, string body)> TryPostAsync(
        string baseUrl, string key, string path, string jsonBody, string? prefer, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, Combine(baseUrl, path))
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json"),
        };
        ApplyAuth(req, key);
        if (!string.IsNullOrEmpty(prefer)) req.Headers.TryAddWithoutValidation("Prefer", prefer);

        using var resp = await Client().SendAsync(req, ct);
        var content = await resp.Content.ReadAsStringAsync(ct);
        var code = (int)resp.StatusCode;
        if (!resp.IsSuccessStatusCode) return (false, null, code, content);
        if (string.IsNullOrWhiteSpace(content)) return (true, null, code, content);
        try
        {
            using var doc = JsonDocument.Parse(content);
            return (true, doc.RootElement.Clone(), code, content);
        }
        catch
        {
            return (true, null, code, content);
        }
    }

    public async Task DeleteLinkAsync(int organizationId, Guid linkId, CancellationToken ct)
    {
        var link = await _links.GetByIdAsync(organizationId, linkId, ct)
            ?? throw new KeyNotFoundException("Link not found.");
        if (!link.IsActive) return; // already unlinked — idempotent
        link.IsActive = false;
        link.UpdatedAtUtc = DateTime.UtcNow;
        await _links.SaveAsync(ct);
    }

    private static CustomerLinkResponse MapLink(TradingCustomerLink l, Person? person) => new()
    {
        Id = l.Id,
        PersonId = l.PersonId,
        PersonName = PersonDisplayName(person ?? l.Person),
        ErpCompanyId = l.ErpCompanyId,
        ErpCustomerId = l.ErpCustomerId,
        ErpCustomerName = l.ErpCustomerName,
        LinkedAtUtc = l.LinkedAtUtc,
    };

    private static string? PersonDisplayName(Person? p)
    {
        if (p is null) return null;
        var name = $"{p.FirstName} {p.LastName}".Trim();
        return string.IsNullOrWhiteSpace(name) ? (p.CompanyName ?? "(unnamed)") : name;
    }

    // ───────── HTTP helpers ─────────

    private async Task<(bool ok, string? error)> VerifyAsync(string baseUrl, string key, CancellationToken ct)
    {
        try
        {
            using var doc = await GetJsonAsync(baseUrl, key, "companies?select=id&limit=1", ct);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private async Task<JsonDocument> GetJsonAsync(string baseUrl, string key, string relativeQuery, CancellationToken ct)
    {
        var url = Combine(baseUrl, relativeQuery);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        ApplyAuth(req, key);
        using var resp = await Client().SendAsync(req, ct);
        var content = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"ERP read failed ({(int)resp.StatusCode}): {Trim(content)}");
        return JsonDocument.Parse(string.IsNullOrWhiteSpace(content) ? "[]" : content);
    }

    private async Task<JsonElement> RpcAsync(string baseUrl, string key, string fn, string jsonBody, CancellationToken ct)
    {
        var url = Combine(baseUrl, $"rpc/{fn}");
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json"),
        };
        ApplyAuth(req, key);
        using var resp = await Client().SendAsync(req, ct);
        var content = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Sales order push failed ({(int)resp.StatusCode}): {Trim(content)}");
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(content) ? "{}" : content);
        return doc.RootElement.Clone();
    }

    private static void ApplyAuth(HttpRequestMessage req, string key)
    {
        // Supabase/PostgREST requires BOTH the apikey header and a bearer token.
        req.Headers.TryAddWithoutValidation("apikey", key);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        req.Headers.Accept.ParseAdd("application/json");
    }

    // ───────── small helpers ─────────

    private async Task<bool> IsGeneralAsync(int organizationId)
    {
        var org = await _orgRepo.GetByIdAsync(organizationId);
        return string.Equals(org?.OrganizationType, OrganizationTypes.General, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Returns (baseUrl, decryptedKey, boundCompanyId) when the feature is
    /// enabled, else null. Read endpoints degrade to empty lists — the frontend gates
    /// on /status.</summary>
    private async Task<(string baseUrl, string key, int companyId)?> EnsureEnabledAsync(int organizationId, CancellationToken ct)
    {
        if (!await IsGeneralAsync(organizationId)) return null;
        var connection = await _connections.GetActiveTradingConnectionAsync(organizationId, ct);
        if (connection is null || string.IsNullOrEmpty(connection.OutboundKeyCiphertext)) return null;
        if (!int.TryParse(connection.RemoteOrgId, out var companyId) || companyId <= 0) return null;
        return (connection.RemoteFunctionsUrl, _crypto.Unprotect(connection.OutboundKeyCiphertext), companyId);
    }

    /// <summary>Decodes a connectionCRM token: <c>crmconn_&lt;base64url(json)&gt;</c> where
    /// json = { v, url, companyId, company, key }. Throws on any malformation.</summary>
    private static (string url, int companyId, string? company, string key) DecodeToken(string? token)
    {
        const string prefix = "crmconn_";
        if (string.IsNullOrWhiteSpace(token) || !token.StartsWith(prefix, StringComparison.Ordinal))
            throw new InvalidOperationException("Invalid connection token.");

        var b64 = token.Substring(prefix.Length).Replace('-', '+').Replace('_', '/');
        switch (b64.Length % 4) { case 2: b64 += "=="; break; case 3: b64 += "="; break; }

        string json;
        try { json = Encoding.UTF8.GetString(Convert.FromBase64String(b64)); }
        catch { throw new InvalidOperationException("Connection token is malformed."); }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var url = root.TryGetProperty("url", out var u) ? u.GetString() : null;
        var companyId = root.TryGetProperty("companyId", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : 0;
        var company = root.TryGetProperty("company", out var n) ? n.GetString() : null;
        var key = root.TryGetProperty("key", out var k) ? k.GetString() : null;
        if (string.IsNullOrWhiteSpace(url) || companyId <= 0 || string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("Connection token is missing required fields.");
        return (url!, companyId, company, key!);
    }

    private static string NormalizeBaseUrl(string raw)
    {
        var url = (raw ?? string.Empty).Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(url))
            throw new InvalidOperationException("A base URL is required.");
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The ERP base URL must be https://.");
        // Accept either the bare project URL or one already ending in /rest/v1.
        if (!url.EndsWith("/rest/v1", StringComparison.OrdinalIgnoreCase))
            url += "/rest/v1";
        return url;
    }

    private static string Combine(string baseUrl, string path) => $"{baseUrl.TrimEnd('/')}/{path}";

    private static string? HostOf(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : null;

    private static string Trim(string s) => s.Length > 500 ? s[..500] : s;

    private static string? GetString(JsonElement e, string prop)
        => e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int GetInt(JsonElement e, string prop)
        => e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;

    private static long GetLong(JsonElement e, string prop)
        => e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

    private static bool GetBool(JsonElement e, string prop)
        => e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.True;

    private static decimal? GetDecimalOrNull(JsonElement e, string prop)
    {
        if (!e.TryGetProperty(prop, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDecimal(),
            JsonValueKind.String => decimal.TryParse(v.GetString(), out var d) ? d : null,
            _ => null,
        };
    }
}
