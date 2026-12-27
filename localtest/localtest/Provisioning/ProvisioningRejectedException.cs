using Altinn.Register.Localtest.TestData;

namespace Localtest.Provisioning;

/// <summary>
/// A provisioning the app's own artefacts make impossible, so registering the app again changes nothing until they are
/// fixed: its test data has errors (the Register refused it, or Access Management could not import the app's parties), or
/// a platform service refused an artefact as invalid (400, 422). The owner's decision of 2026-12-27: "Errors in
/// testData.json should make the app registration fail and the app should stop with an obvious error". The front door
/// reports it as the provisioning state <c>rejected</c> with every error, which the runners print before they stop the app
/// and do not retry.
/// </summary>
public sealed class ProvisioningRejectedException(string message, IReadOnlyList<string> errors) : Exception(message)
{
    /// <summary>One line per error: the entry, what is wrong, what to do.</summary>
    public IReadOnlyList<string> Errors { get; } = errors;

    /// <summary>The app's test data has errors; the Register kept its previous data.</summary>
    public static ProvisioningRejectedException TestData(string org, string app, IReadOnlyList<string> errors)
        => new(
            $"the test data of {org}/{app} (App/wwwroot/testData.json) has {errors.Count} error(s), so the Register refused it and kept its previous data. "
                + $"The format and the rules: {TestDataValidator.DocsUrl}",
            errors);
}
