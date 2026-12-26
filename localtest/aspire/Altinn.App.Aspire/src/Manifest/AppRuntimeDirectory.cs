using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace Altinn.App.Aspire.Manifest;

/// <summary>
/// A v9 app's local run, from the runtime version's contract (<c>src/common/app-contract/runtime-versions/9.json</c>
/// in the vendored studioctl tree, embedded): the runtime directory's configuration files and the environment the app
/// starts with. A port of studioctl's <c>internal/cmd/app/runtimedir.go</c> and <c>setup.go</c>
/// (<c>runtimeConfiguration</c>, <c>newRuntimeVersionRunEnv</c>), held to the golden file's
/// <c>runtimeVersionCases</c>.
/// </summary>
internal sealed class AppRuntimeDirectory
{
    /// <summary>The runtime version the package gives an app on one: the only one the contract has.</summary>
    public const int RuntimeVersion = 9;

    /// <summary>Where a runtime version's setup mounts the runtime directory in a container.</summary>
    public const string ContainerRuntimeDirectory = "/mnt/altinn-runtime";

    /// <summary>The app's version in a local run, which has no release.</summary>
    private const string LocalAppVersion = "local";

    private static readonly Lazy<AppRuntimeDirectory> _version9 = new(() => Load(RuntimeVersion));

    private readonly IReadOnlyList<(string Name, bool Optional)> _configurationFiles;
    private readonly IReadOnlyList<string> _appSecretsFiles;
    private readonly IReadOnlyList<(string Name, bool Common)> _localRunKeys;
    private readonly IReadOnlyList<StartupValue> _startupValues;

    private AppRuntimeDirectory(
        string configurationDirectory,
        IReadOnlyList<(string Name, bool Optional)> configurationFiles,
        string appSecretsDirectory,
        IReadOnlyList<string> appSecretsFiles,
        string provisionedSecretsDirectory,
        IReadOnlyList<(string Name, bool Common)> localRunKeys,
        IReadOnlyList<StartupValue> startupValues
    )
    {
        ConfigurationDirectory = configurationDirectory;
        _configurationFiles = configurationFiles;
        AppSecretsDirectory = appSecretsDirectory;
        _appSecretsFiles = appSecretsFiles;
        ProvisionedSecretsDirectory = provisionedSecretsDirectory;
        _localRunKeys = localRunKeys;
        _startupValues = startupValues;
    }

    /// <summary>Runtime version 9's setup.</summary>
    public static AppRuntimeDirectory Version9 => _version9.Value;

    /// <summary>The runtime configuration's subdirectory (<c>runtime-config</c>).</summary>
    public string ConfigurationDirectory { get; }

    /// <summary>The app's own secrets' subdirectory (<c>app-secrets</c>).</summary>
    public string AppSecretsDirectory { get; }

    /// <summary>The provisioned secrets' subdirectory (<c>provisioned-secrets</c>), the secrets directory.</summary>
    public string ProvisionedSecretsDirectory { get; }

    /// <summary>
    /// Each configuration file's contents, by name: the value of every key a local run gets, from
    /// <paramref name="values" /> (<see cref="AppEnvironment.PlatformValues" />), the common file first and the
    /// environment's next. An empty value is no value.
    /// </summary>
    public SortedDictionary<string, SortedDictionary<string, object>> Configuration(
        IReadOnlyDictionary<string, OriginValue> values
    )
    {
        var common = _configurationFiles[0].Name;
        var environment = _configurationFiles[1].Name;
        var files = new SortedDictionary<string, SortedDictionary<string, object>>(StringComparer.Ordinal)
        {
            [common] = new(StringComparer.Ordinal),
            [environment] = new(StringComparer.Ordinal),
        };
        foreach (var (name, isCommon) in _localRunKeys)
        {
            if (!values.TryGetValue(name.Replace(":", "__", StringComparison.Ordinal), out var value))
            {
                continue;
            }
            if (value.IsLiteral && value.Text.Length == 0)
            {
                continue;
            }
            var target = files[isCommon ? common : environment];
            var path = name.Split(':');
            foreach (var segment in path[..^1])
            {
                if (!target.TryGetValue(segment, out var child) || child is not SortedDictionary<string, object> nested)
                {
                    nested = new SortedDictionary<string, object>(StringComparer.Ordinal);
                    target[segment] = nested;
                }
                target = nested;
            }
            target[path[^1]] = value;
        }
        return files;
    }

    /// <summary>
    /// The environment an app on the runtime version starts with: the startup values of its setup, from the contract's
    /// local run values, and <see cref="AppEnvironment.AppRun" />. A startup value from the contract overrides
    /// <paramref name="current" />, apart from the OTLP endpoint, which the shell may choose.
    /// </summary>
    public SortedDictionary<string, OriginValue> Environment(
        IEnumerable<string> current,
        AppId appId,
        string runtimeDirectory,
        string keysDirectory,
        string otlpEndpoint,
        string kestrelUrl,
        IEnumerable<KeyValuePair<string, OriginValue>>? fakes = null
    )
    {
        var values = new SortedDictionary<string, OriginValue>(StringComparer.Ordinal);
        foreach (var entry in current)
        {
            var at = entry.IndexOf('=', StringComparison.Ordinal);
            if (at > 0)
            {
                values.TryAdd(entry[..at], OriginValue.Literal(entry[(at + 1)..]));
            }
        }
        values[AppEnvironment.AppRun] = OriginValue.Literal("1");
        if (values.TryGetValue(AppEnvironment.OtlpEndpoint, out var shell) && shell.IsLiteral && shell.Text.Length > 0)
        {
            otlpEndpoint = shell.Text;
        }
        string Placeholders(string format) =>
            format
                .Replace("{org}", appId.Org, StringComparison.Ordinal)
                .Replace("{app}", appId.App, StringComparison.Ordinal)
                .Replace("{appVersion}", LocalAppVersion, StringComparison.Ordinal)
                .Replace(
                    "{runtimeVersion}",
                    RuntimeVersion.ToString(CultureInfo.InvariantCulture),
                    StringComparison.Ordinal
                );
        foreach (var startup in _startupValues)
        {
            switch (startup)
            {
                case { Value: { } value }:
                    values[startup.Name] = OriginValue.Literal(value);
                    break;
                case { Format: { } format }:
                    values[startup.Name] = OriginValue.Literal(Placeholders(format));
                    break;
                case { Attributes: { } attributes }:
                    values[startup.Name] = OriginValue.Literal(
                        string.Join(',', attributes.Select(a => a.Name + "=" + Placeholders(a.Value)))
                    );
                    break;
                case { Studioctl: { } optional }:
                    var chosen = startup.Name switch
                    {
                        "ALTINN_RUNTIME_DIRECTORY" => runtimeDirectory,
                        "ALTINN_KEYS_DIRECTORY" => keysDirectory,
                        AppEnvironment.OtlpEndpoint => otlpEndpoint,
                        AppEnvironment.KestrelUrl => kestrelUrl,
                        _ => optional
                            ? ""
                            : throw new InvalidOperationException(
                                $"The package cannot choose the startup value {startup.Name}; update the package."
                            ),
                    };
                    if (chosen.Length > 0)
                    {
                        values[startup.Name] = OriginValue.Literal(chosen);
                    }
                    else if (!optional)
                    {
                        throw new InvalidOperationException($"The package has no value for {startup.Name}.");
                    }
                    break;
            }
        }
        // The stack's fakes (AppEnvironment.StackFakes) are the app's own third-party settings, not runtime
        // configuration: environment variables, as for a v8 app, unless the shell has them.
        foreach (var (key, value) in fakes ?? [])
        {
            values.TryAdd(key, value);
        }
        return values;
    }

    /// <summary>
    /// Writes the runtime directory at <paramref name="directory" />, owner-only: the configuration files with
    /// <paramref name="port" /> in the origin's holes, and an empty app secrets file unless there is one. Written
    /// before every start, since the port can differ between starts.
    /// </summary>
    public void Write(
        string directory,
        SortedDictionary<string, SortedDictionary<string, object>> configuration,
        int port
    )
    {
        var configurationDirectory = Path.Combine(directory, ConfigurationDirectory);
        var appSecretsDirectory = Path.Combine(directory, AppSecretsDirectory);
        foreach (var subdirectory in new[] { directory, configurationDirectory, appSecretsDirectory })
        {
            AppSecrets.CreateOwnerOnlyDirectory(subdirectory);
        }
        foreach (var (name, optional) in _configurationFiles)
        {
            if (optional)
            {
                continue;
            }
            AppSecrets.WriteOwnerOnly(
                configurationDirectory,
                name,
                Json(configuration.GetValueOrDefault(name) ?? new(StringComparer.Ordinal), port)
            );
        }
        foreach (var name in _appSecretsFiles)
        {
            if (!File.Exists(Path.Combine(appSecretsDirectory, name)))
            {
                AppSecrets.WriteOwnerOnly(appSecretsDirectory, name, "{}\n");
            }
        }
    }

    /// <summary>
    /// A configuration file as studioctl writes it (Go's <c>json.MarshalIndent</c> of a map, two spaces, sorted keys,
    /// a trailing line break), with <paramref name="port" /> in the holes.
    /// </summary>
    public static string Json(SortedDictionary<string, object> contents, int port)
    {
        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, IndentSize = 2 }))
        {
            WriteObject(writer, contents, port);
        }
        return Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }

    private static void WriteObject(Utf8JsonWriter writer, SortedDictionary<string, object> contents, int port)
    {
        writer.WriteStartObject();
        foreach (var (key, value) in contents)
        {
            writer.WritePropertyName(key);
            if (value is SortedDictionary<string, object> nested)
            {
                WriteObject(writer, nested, port);
            }
            else
            {
                writer.WriteStringValue(((OriginValue)value).Render(port));
            }
        }
        writer.WriteEndObject();
    }

    private static AppRuntimeDirectory Load(int version)
    {
        var name = $"Altinn.App.Aspire.runtime-versions.{version}.json";
        using var stream =
            Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The package has no contract of runtime version {version}.");
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        var directory = root.GetProperty("runtimeDirectory");
        var configuration = directory.GetProperty("runtimeConfiguration");
        var appSecrets = directory.GetProperty("appSecrets");
        var provisioned = directory.GetProperty("provisionedSecrets");

        var keys = new List<(string Name, bool Common)>();
        foreach (
            var section in new[]
            {
                root.GetProperty("runtimeConfiguration"),
                root.GetProperty("formsApp").GetProperty("runtimeConfiguration"),
            }
        )
        {
            foreach (var key in section.EnumerateObject())
            {
                if (!key.Value.TryGetProperty("localRun", out var localRun) || !localRun.GetBoolean())
                {
                    continue;
                }
                var common =
                    key.Value.TryGetProperty("deployed", out var deployed)
                    && deployed.ValueKind == JsonValueKind.String
                    && deployed.GetString() == "common";
                keys.Add((key.Name, common));
            }
        }

        var startupValues = new List<StartupValue>();
        foreach (var startup in root.GetProperty("startupValues").EnumerateArray())
        {
            if (!startup.TryGetProperty("localRun", out var localRun))
            {
                continue;
            }
            startupValues.Add(
                new StartupValue(
                    startup.GetProperty("name").GetString()!,
                    localRun.TryGetProperty("value", out var value) ? value.GetString() : null,
                    localRun.TryGetProperty("format", out var format) ? format.GetString() : null,
                    localRun.TryGetProperty("attributes", out var attributes)
                        ?
                        [
                            .. attributes
                                .EnumerateArray()
                                .Select(a => (a.GetProperty("name").GetString()!, a.GetProperty("value").GetString()!)),
                        ]
                        : null,
                    localRun.TryGetProperty("studioctl", out var studioctl)
                        ? studioctl.TryGetProperty("optional", out var optional) && optional.GetBoolean()
                        : null
                )
            );
        }

        return new AppRuntimeDirectory(
            configuration.GetProperty("name").GetString()!,
            [
                .. configuration
                    .GetProperty("files")
                    .EnumerateArray()
                    .Select(f =>
                        (
                            f.GetProperty("name").GetString()!,
                            f.TryGetProperty("optional", out var optional) && optional.GetBoolean()
                        )
                    ),
            ],
            appSecrets.GetProperty("name").GetString()!,
            [.. appSecrets.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("name").GetString()!)],
            provisioned.GetProperty("name").GetString()!,
            keys,
            startupValues
        );
    }

    /// <summary>A startup value's local run source: exactly one of the four is set.</summary>
    private sealed record StartupValue(
        string Name,
        string? Value,
        string? Format,
        IReadOnlyList<(string Name, string Value)>? Attributes,
        bool? Studioctl
    );
}
