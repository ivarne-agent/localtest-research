using System.Collections.Concurrent;
using Aspire.Hosting.ApplicationModel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Altinn.App.Aspire.Tests;

/// <summary>
/// The app's registration with the front door against an in-process fake of the localtest container's registration
/// API: the <c>PUT</c> on the app's ready event and the <c>provision</c> command, the <c>DELETE</c> of
/// <c>deprovision</c>, the dev-server route, and a refusal or an unreachable front door as a degraded app.
/// </summary>
public sealed class FrontDoorRegistrationTests : IAsyncLifetime
{
    private readonly ConcurrentQueue<(string Method, string Path, string Body)> _requests = new();
    private WebApplication? _frontDoor;
    private int _status = StatusCodes.Status200OK;
    private string? _body;

    private Uri Platform() => new(_frontDoor!.Urls.Single() + "/");

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _frontDoor = builder.Build();
        _frontDoor.Run(async context =>
        {
            // Only the registration API is recorded: anything on this machine that probes loopback ports (studioctl-server's
            // app discovery asks every listener for /{org}/{app}/api/v1/applicationmetadata) must not fail a test.
            if (context.Request.Path.StartsWithSegments("/localtest/api", StringComparison.Ordinal))
            {
                using var reader = new StreamReader(context.Request.Body);
                _requests.Enqueue((context.Request.Method, context.Request.Path.Value!, await reader.ReadToEndAsync()));
            }
            context.Response.StatusCode = _status;
            await context.Response.WriteAsync(
                _body
                    ?? (
                        _status == 200
                            ? "{\"provisioning\":{\"state\":\"succeeded\"}}"
                            : "{\n\"title\":\"Provisioning failed\"\n}"
                    )
            );
        });
        await _frontDoor.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_frontDoor is not null)
        {
            await _frontDoor.DisposeAsync();
        }
    }

    private static (SampleModel Model, IHost Built) Sample()
    {
        var model = SampleModel.Build();
        return (model, model.Builder.Build());
    }

    private AppProvisioning Provisioning(int appPort) => new(new AppId("ttd", "testapp"), Platform, () => appPort);

    [Fact]
    public async Task ProvisionPutsTheAppsAddressAndDeprovisionDeletesIt()
    {
        var (model, built) = Sample();
        using var _ = built;
        var provisioning = Provisioning(14364);
        var cancellationToken = TestContext.Current.CancellationToken;

        var provisioned = await provisioning.ProvisionAsync(built.Services, model.App!.Resource, cancellationToken);
        var deprovisioned = await provisioning.DeprovisionAsync(built.Services, model.App.Resource, cancellationToken);

        Assert.Equal(
            [
                ("PUT", "/localtest/api/apps/ttd/testapp", """{"url":"http://host.docker.internal:14364"}"""),
                ("DELETE", "/localtest/api/apps/ttd/testapp", ""),
            ],
            _requests
        );
        Assert.Equal(ProvisioningState.Succeeded, provisioned.State);
        Assert.Contains(
            $"PUT {Platform()}localtest/api/apps/ttd/testapp answered 200: {{\"provisioning\":{{\"state\":\"succeeded\"}}}}",
            provisioned.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(ProvisioningState.Deprovisioned, deprovisioned.State);
    }

    [Fact]
    public async Task ARefusalIsADegradedAppWithTheFrontDoorsAnswer()
    {
        var (model, built) = Sample();
        using var _ = built;
        _status = StatusCodes.Status502BadGateway;
        var provisioning = Provisioning(14364);

        var status = await provisioning.ProvisionAsync(
            built.Services,
            model.App!.Resource,
            TestContext.Current.CancellationToken
        );
        var health = await new ProvisioningHealthCheck(provisioning).CheckHealthAsync(
            new HealthCheckContext(),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(ProvisioningState.Failed, status.State);
        Assert.Contains(
            "answered 502: { \"title\":\"Provisioning failed\" }",
            status.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(HealthStatus.Degraded, health.Status);
        Assert.Equal(status.Message, health.Description);
    }

    [Fact]
    public async Task ARejectionIsAnUnhealthyAppWithEveryError()
    {
        // The front door rejected the provisioning (test data with errors): the app is stopped, as studioctl run does.
        var (model, built) = Sample();
        using var _ = built;
        _status = StatusCodes.Status422UnprocessableEntity;
        _body =
            """{"title":"Provisioning rejected","status":422,"detail":"ttd/testapp cannot be provisioned: its test data has 2 error(s)","errors":["person userId 7001: bad ssn","organisation partyId 2: bad number"]}""";
        var provisioning = Provisioning(14364);

        var status = await provisioning.ProvisionAsync(
            built.Services,
            model.App!.Resource,
            TestContext.Current.CancellationToken
        );
        var health = await new ProvisioningHealthCheck(provisioning).CheckHealthAsync(
            new HealthCheckContext(),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(ProvisioningState.Rejected, status.State);
        Assert.EndsWith(
            "rejected: ttd/testapp cannot be provisioned: its test data has 2 error(s)"
                + Environment.NewLine
                + "- person userId 7001: bad ssn"
                + Environment.NewLine
                + "- organisation partyId 2: bad number",
            status.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(HealthStatus.Unhealthy, health.Status);
    }

    [Fact]
    public async Task AnUnreachableFrontDoorIsADegradedAppWithTheUrl()
    {
        var (model, built) = Sample();
        using var _ = built;
        var platform = Platform();
        await _frontDoor!.StopAsync(TestContext.Current.CancellationToken);
        var provisioning = new AppProvisioning(new AppId("ttd", "testapp"), () => platform, () => 14364);

        var status = await provisioning.ProvisionAsync(
            built.Services,
            model.App!.Resource,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(ProvisioningState.Failed, status.State);
        Assert.Contains(
            $"provision failed ({platform}localtest/api/apps/ttd/testapp)",
            status.Message,
            StringComparison.Ordinal
        );
        provisioning.Reset();
        Assert.Equal(ProvisioningState.NotRun, provisioning.Status.State);
    }

    /// <summary>The gated check, as AddAltinnApp registers it with ProvisionWhenReady.</summary>
    private static ProvisioningHealthCheck Gated(AppProvisioning provisioning, IHost built, IResource app) =>
        new(provisioning, built.Services, app, "app_provisioning", gate: true);

    /// <summary>Publishes the app's HTTP check result as Aspire's health monitor does after a run.</summary>
    private static Task HttpCheck(IHost built, IResource app, HealthStatus? status) =>
        built
            .Services.GetRequiredService<ResourceNotificationService>()
            .PublishUpdateAsync(
                app,
                s =>
                    (s with { State = KnownResourceStates.Running }).WithHealthReports([
                        new HealthReportSnapshot("app_http__health_200_check", status, null, null),
                        new HealthReportSnapshot("app_provisioning", null, null, null),
                    ])
            );

    private static Task<HealthCheckResult> Check(ProvisioningHealthCheck check) =>
        check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

    [Fact]
    public async Task TheGatedCheckIsUnhealthyAndCallsNothingUntilTheAppAnswers()
    {
        var (model, built) = Sample();
        using var _ = built;
        var provisioning = Provisioning(14364);
        var check = Gated(provisioning, built, model.App!.Resource);

        var beforeAnyRun = await Check(check);
        await HttpCheck(built, model.App.Resource, HealthStatus.Unhealthy);
        var whileStarting = await Check(check);

        Assert.Equal(HealthStatus.Unhealthy, beforeAnyRun.Status);
        Assert.Equal(HealthStatus.Unhealthy, whileStarting.Status);
        Assert.Equal("not provisioned yet: waiting for the app's health check", whileStarting.Description);
        Assert.Empty(_requests);
        Assert.Equal(ProvisioningState.NotRun, provisioning.Status.State);
    }

    [Fact]
    public async Task TheGatedCheckProvisionsOnceTheAppAnswersAndIsHealthyOnlyThen()
    {
        var (model, built) = Sample();
        using var _ = built;
        var provisioning = Provisioning(14364);
        var check = Gated(provisioning, built, model.App!.Resource);
        await HttpCheck(built, model.App.Resource, HealthStatus.Healthy);

        var first = await Check(check);
        var second = await Check(check);

        Assert.Equal(HealthStatus.Healthy, first.Status);
        Assert.Equal(HealthStatus.Healthy, second.Status);
        Assert.Equal(
            [("PUT", "/localtest/api/apps/ttd/testapp", """{"url":"http://host.docker.internal:14364"}""")],
            _requests
        );
        Assert.Equal(ProvisioningState.Succeeded, provisioning.Status.State);
    }

    [Fact]
    public async Task APlatformFailureKeepsTheGatedCheckUnhealthyAndTheNextCheckTriesAgain()
    {
        var (model, built) = Sample();
        using var _ = built;
        _status = StatusCodes.Status502BadGateway;
        var provisioning = Provisioning(14364);
        var check = Gated(provisioning, built, model.App!.Resource);
        await HttpCheck(built, model.App.Resource, HealthStatus.Healthy);

        var failed = await Check(check);
        _status = StatusCodes.Status200OK;
        var retried = await Check(check);

        Assert.Equal(HealthStatus.Unhealthy, failed.Status);
        Assert.Contains("answered 502", failed.Description, StringComparison.Ordinal);
        Assert.Equal(HealthStatus.Healthy, retried.Status);
        Assert.Equal(2, _requests.Count);
    }

    [Fact]
    public async Task ARejectionKeepsTheGatedCheckUnhealthyWithoutAnotherCall()
    {
        var (model, built) = Sample();
        using var _ = built;
        _status = StatusCodes.Status422UnprocessableEntity;
        _body =
            """{"title":"Provisioning rejected","status":422,"detail":"bad test data","errors":["person userId 7001: bad ssn"]}""";
        var provisioning = Provisioning(14364);
        var check = Gated(provisioning, built, model.App!.Resource);
        await HttpCheck(built, model.App.Resource, HealthStatus.Healthy);

        var rejected = await Check(check);
        var again = await Check(check);

        Assert.Equal(HealthStatus.Unhealthy, rejected.Status);
        Assert.Equal(HealthStatus.Unhealthy, again.Status);
        Assert.Single(_requests);
        Assert.Equal(ProvisioningState.Rejected, provisioning.Status.State);
    }

    [Fact]
    public async Task AfterDeprovisionTheGatedCheckIsDegradedAndDoesNotProvisionAgainUntilAsked()
    {
        var (model, built) = Sample();
        using var _ = built;
        var provisioning = Provisioning(14364);
        var check = Gated(provisioning, built, model.App!.Resource);
        await HttpCheck(built, model.App.Resource, HealthStatus.Healthy);
        var cancellationToken = TestContext.Current.CancellationToken;

        await Check(check);
        await provisioning.DeprovisionAsync(built.Services, model.App.Resource, cancellationToken);
        var deprovisioned = await Check(check);
        await provisioning.ProvisionAsync(built.Services, model.App.Resource, cancellationToken);
        var provisionedAgain = await Check(check);
        provisioning.Reset();
        var afterRestart = await Check(check);

        Assert.Equal(HealthStatus.Degraded, deprovisioned.Status);
        Assert.Equal(HealthStatus.Healthy, provisionedAgain.Status);
        Assert.Equal(HealthStatus.Healthy, afterRestart.Status);
        Assert.Equal(["PUT", "DELETE", "PUT", "PUT"], _requests.Select(r => r.Method));
    }

    [Fact]
    public async Task WithoutTheGateTheCheckIsHealthyBeforeAnyProvisioning()
    {
        var provisioning = Provisioning(14364);

        var health = await Check(new ProvisioningHealthCheck(provisioning));

        Assert.Equal(HealthStatus.Healthy, health.Status);
        Assert.Empty(_requests);
    }

    [Fact]
    public async Task TheDevServerRouteIsAPutOfItsAddress()
    {
        var answer = await FrontDoorClient.PutAsync(
            Platform(),
            FrontDoorClient.DevServerPath,
            FrontDoorClient.HostAddress(8080),
            TestContext.Current.CancellationToken
        );

        Assert.True(answer.Succeeded);
        Assert.Equal(
            [("PUT", "/localtest/api/routes/frontend-dev-server", """{"url":"http://host.docker.internal:8080"}""")],
            _requests
        );
    }
}
