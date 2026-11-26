using BreakFix.Core.Checks;

namespace BreakFix.Core;

/// <summary>
/// Runs a set of checks against a context and assembles a <see cref="ScanReport"/>.
/// Each check is isolated: a thrown exception becomes an Error result rather than
/// aborting the whole scan.
/// </summary>
public sealed class ScanEngine
{
    private readonly List<ICheck> _checks;

    public ScanEngine(IEnumerable<ICheck> checks) => _checks = checks.ToList();

    /// <summary>The default check set. Add new checks here to register them.</summary>
    public static ScanEngine CreateDefault() => new(new ICheck[]
    {
        // Device health (go / no-go) first.
        new DiskHealthCheck(),
        new BatteryCheck(),
        new PendingRebootCheck(),
        new DiskSpaceCheck(),
        // Then data & migration.
        new AccountTypeCheck(),
        new BitLockerCheck(),
        new OneDriveCheck(),
        new ChromiumBrowserCheck("Google Chrome", p => p.ChromeUserData),
        new ChromiumBrowserCheck("Microsoft Edge", p => p.EdgeUserData),
        new FirefoxCheck(),
        new OutlookPstCheck(),
        new NetworkDriveCheck(),
        new PrinterInfoCheck(),
        new InstalledAppsCheck(),
    });

    /// <param name="onResult">
    /// Optional callback fired after each check completes — used by the GUI to update
    /// module status and stream output live. The CLI omits it.
    /// </param>
    /// <param name="onCheckStarting">
    /// Optional callback fired with the check's Id just before it runs — lets the GUI
    /// highlight the module that is currently being scanned. The CLI omits it.
    /// </param>
    public void Run(CheckContext context, ScanReport report,
        Action<CheckResult>? onResult = null, Action<string>? onCheckStarting = null)
    {
        foreach (var check in _checks)
        {
            onCheckStarting?.Invoke(check.Id);
            context.Log($"Checking: {check.Title} ...");
            CheckResult result;
            try
            {
                result = check.Run(context);
            }
            catch (Exception ex)
            {
                result = new CheckResult
                {
                    CheckId = check.Id,
                    Title = check.Title,
                    Status = CheckStatus.Error,
                    Headline = $"Check failed to run: {ex.Message}"
                };
            }

            report.Results.Add(result);
            onResult?.Invoke(result);
        }
    }
}
