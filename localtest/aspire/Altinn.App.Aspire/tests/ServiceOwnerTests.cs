using Altinn.App.Aspire.Manifest;

namespace Altinn.App.Aspire.Tests;

/// <summary>
/// The stack serves one service owner, as a runtime cluster does (<see cref="AltinnLocaltestOptions.ServiceOwner" />,
/// default the manifest's <c>ttd</c>; studioctl's <c>env up --service-owner</c>): it fills the proxy's and the front
/// door's <c>{{serviceOwner}}</c>, is validated as upstream's <c>serviceowner.Parse</c>, and <c>AddAltinnApp</c>
/// refuses an app of another org with the option that serves it.
/// </summary>
public sealed class ServiceOwnerTests
{
    [Fact]
    public void TheDefaultIsTtdAndTheOptionFillsThePlaceholder()
    {
        Assert.Equal("ttd", SampleModel.Build([]).Localtest.Resource.Stack.Origin.ServiceOwner);
        var model = SampleModel.Build([], configure: o => o.ServiceOwner = "digdir");
        Assert.Equal("digdir", model.Localtest.Resource.Stack.Origin.ServiceOwner);
        var origin = model.Localtest.Resource.Stack.Origin;
        var proxy = LocaltestManifest.Default.Containers["platform-proxy"].Envs["PLATFORM_PROXY_SERVICEOWNER"];
        Assert.Equal("digdir", origin.Resolve(proxy).Text);
    }

    [Theory]
    [InlineData("TTD")]
    [InlineData("t-td")]
    [InlineData("")]
    [InlineData("abcdefghijabcdefghijabcdefghijabcdefghijk")]
    public void AServiceOwnerThatIsNotACodeIsRefused(string owner)
    {
        var error = Assert.Throws<ArgumentException>(() =>
            SampleModel.Build([], configure: o => o.ServiceOwner = owner)
        );
        Assert.Contains("ServiceOwner", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAppOfAnotherOrgIsRefusedWithTheOptionForItsOrg()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            SampleModel.Build([], withApp: true, configure: o => o.ServiceOwner = "digdir")
        );
        Assert.Contains("ttd/testapp is an app of ttd", error.Message, StringComparison.Ordinal);
        Assert.Contains("serves the service owner digdir", error.Message, StringComparison.Ordinal);
        Assert.Contains("o.ServiceOwner = \"ttd\"", error.Message, StringComparison.Ordinal);
        Assert.Contains("--service-owner ttd", error.Message, StringComparison.Ordinal);
    }
}
