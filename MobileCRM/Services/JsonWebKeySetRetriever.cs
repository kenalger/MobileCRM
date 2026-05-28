using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;

namespace MobileCRM.Services;

// Fetches JsonWebKeySet documents for ConfigurationManager. The framework
// ships OpenIdConnectConfigurationRetriever (returns OpenIdConnectConfiguration)
// but not a JWKS-only retriever, so we implement the small IConfigurationRetriever
// interface against the same IDocumentRetriever abstraction.
//
// Used by Program.cs to validate Paylalo-issued JWTs against the public keys
// at https://<paylalo>/auth/v1/.well-known/jwks.json. The key type/algorithm
// (ES256, RS256, etc.) is read from each JWK — this retriever doesn't care.
// See AUTH_HANDOFF.md.
public sealed class JsonWebKeySetRetriever : IConfigurationRetriever<JsonWebKeySet>
{
    public async Task<JsonWebKeySet> GetConfigurationAsync(
        string address,
        IDocumentRetriever retriever,
        CancellationToken cancel)
    {
        var json = await retriever.GetDocumentAsync(address, cancel);
        return new JsonWebKeySet(json);
    }
}
