namespace MobileCRM.Services;

/// <summary>
/// Thrown when a non-super-admin tries to sign in while platform maintenance is
/// enabled.
///
/// A distinct type rather than UnauthorizedAccessException so the controller
/// can answer 503 with <c>code: "maintenance"</c> instead of 401 — the client
/// needs to tell "we're down for maintenance" apart from "your password is
/// wrong", and a 401 would send it into the sign-out-and-redirect path.
/// </summary>
public class MaintenanceModeException : Exception
{
    public MaintenanceModeException(string message) : base(message) { }
}
