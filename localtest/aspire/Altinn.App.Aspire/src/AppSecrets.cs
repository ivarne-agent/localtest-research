using System.Text;

namespace Altinn.App.Aspire;

/// <summary>
/// The app's secrets directory, named as the platform names it for a deployed app (the manifest's
/// <c>app.secrets</c>), and the development app codes every runner writes into it: the same bytes as studioctl's
/// <c>appsecrets.WriteDevelopmentAppCodes</c> (a test compares them with its golden file).
/// </summary>
internal static class AppSecrets
{
    /// <summary>
    /// The development app codes: the operator's shape, with the workflow engine's callback code, which the app both
    /// mints and verifies, and the payment provider's, which the app hands the provider with each payment and verifies
    /// on its webhook (the stack's Nets fake sends it back; without it app-lib answers the webhook 500). The codes are
    /// valid from before any local run until long after, because nothing rotates them locally; callback tokens are
    /// signed with HMAC-SHA256, so the app libraries refuse a workflow engine code shorter than 16 bytes.
    /// </summary>
    public const string DevelopmentAppCodes = """
        {
          "AppCodes": {
            "PaymentsCallback": [
              {
                "Code": "LOCAL-DEV-ONLY-payments-callback-secret",
                "ExpiresAt": "2999-01-01T00:00:00Z",
                "Id": "local-dev",
                "IssuedAt": "2020-01-01T00:00:00Z"
              }
            ],
            "WorkflowEngineCallback": [
              {
                "Code": "LOCAL-DEV-ONLY-workflow-engine-callback-secret",
                "ExpiresAt": "2999-01-01T00:00:00Z",
                "Id": "local-dev",
                "IssuedAt": "2020-01-01T00:00:00Z"
              }
            ]
          }
        }

        """;

    /// <summary>
    /// v8 compatibility: the development <c>PaymentsCallback</c> code as environment variables for an app-lib 8 app
    /// (studioctl's <c>appsecrets.V8PaymentsCallbackDefaults</c>). app-lib 8 adds the provisioned files of
    /// <c>AppSettings:RuntimeSecretsDirectory</c> to its configuration only outside Development, so in Development, the
    /// runners' default, it never reads the app codes file. The file's code reaches it as <c>ASPNETCORE_</c>-prefixed
    /// variables, which ASP.NET Core reads into the host configuration, the lowest-ranking source of the app's
    /// configuration: a code the app sets itself (an appsettings file, a variable) wins, whatever the environment's name.
    /// A v9 app reads the codes from the file only.
    /// </summary>
    public static IEnumerable<KeyValuePair<string, string>> V8PaymentsCallbackDefaults()
    {
        const string prefix = "ASPNETCORE_AppCodes__PaymentsCallback__0__";
        yield return new(prefix + "Id", "local-dev");
        yield return new(prefix + "Code", "LOCAL-DEV-ONLY-payments-callback-secret");
        yield return new(prefix + "IssuedAt", "2020-01-01T00:00:00Z");
        yield return new(prefix + "ExpiresAt", "2999-01-01T00:00:00Z");
    }

    /// <summary>
    /// The app's runtime directory under the package's data directory, as studioctl places it
    /// (<c>apps/{org}/{app}/runtime</c>): a v9 app reads its runtime configuration from it, and every app its
    /// provisioned secrets (<see cref="Directory" />).
    /// </summary>
    public static string RuntimeDirectory(string dataDirectory, string org, string app) =>
        Path.Combine(dataDirectory, "apps", org, app, "runtime");

    /// <summary>
    /// The app's secrets directory: the runtime directory's provisioned secrets (<c>provisioned-secrets</c>), as studioctl
    /// places it since altinn-studio#22365.
    /// </summary>
    public static string Directory(string dataDirectory, string org, string app) =>
        Path.Combine(
            RuntimeDirectory(dataDirectory, org, app),
            Manifest.AppRuntimeDirectory.Version9.ProvisionedSecretsDirectory
        );

    /// <summary>Where the package keeps an app's data-protection keys, as studioctl keeps them beside its runtime.</summary>
    public static string KeysDirectory(string dataDirectory, string org, string app) =>
        Path.Combine(dataDirectory, "apps", org, app, "keys");

    /// <summary>
    /// Creates the directory owner-only and writes the app codes into it, owner-only and atomically, unless the file
    /// holds exactly these bytes already (an app polling it is not woken by every run).
    /// </summary>
    public static string WriteDevelopmentAppCodes(string directory, string fileName)
    {
        EnsureDirectory(directory);
        var path = Path.Combine(directory, fileName);
        var payload = Encoding.UTF8.GetBytes(DevelopmentAppCodes.ReplaceLineEndings("\n"));
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(payload))
        {
            return path;
        }
        WriteOwnerOnly(directory, fileName, payload);
        return path;
    }

    /// <summary>
    /// Writes a file into the secrets directory, creating the directory owner-only: owner-only and atomic (a temporary
    /// file in the same directory renamed into place), so an app polling the file never reads a half-written one.
    /// </summary>
    public static void WriteOwnerOnly(string directory, string fileName, string payload) =>
        WriteOwnerOnly(directory, fileName, Encoding.UTF8.GetBytes(payload));

    /// <inheritdoc cref="WriteOwnerOnly(string, string, string)" />
    public static void WriteOwnerOnly(string directory, string fileName, byte[] payload)
    {
        EnsureDirectory(directory);
        var path = Path.Combine(directory, fileName);
        var temporary = Path.Combine(directory, $".{fileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            var create = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                create.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }
            using (var stream = new FileStream(temporary, create))
            {
                stream.Write(payload);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Creates the directory, owner-only.</summary>
    public static void CreateOwnerOnlyDirectory(string directory) => EnsureDirectory(directory);

    private static void EnsureDirectory(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            System.IO.Directory.CreateDirectory(directory);
            return;
        }
        const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        System.IO.Directory.CreateDirectory(directory, ownerOnly);
        File.SetUnixFileMode(directory, ownerOnly);
    }
}
