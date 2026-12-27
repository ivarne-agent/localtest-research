using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Localtest.Nets;

namespace Localtest.Tests;

/// <summary>The Nets tests share the process-wide payment store: one at a time, and nobody else clears it.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class NetsCollection
{
    public const string Name = "Nets";
}

/// <summary>
/// The fake Nets Easy (<c>Nets/</c>): the Payment API as app-lib's <c>NetsClient</c> calls it (create, retrieve,
/// terminate, with its absolute and relative paths), the state machine (created, then paid, cancelled, failed or
/// terminated; idempotent repeats; conflicts), the hosted payment page and its redirects, the inspection API, the
/// webhooks, and the process-wide store.
/// </summary>
[Collection(NetsCollection.Name)]
public sealed class NetsTests
{
    private const string Api = "/localtest/api/nets";
    private const string ReturnUrl = "http://local.altinn.cloud:8000/ttd/payapp/#/instance/501337/0b4f7c1e-7c1e-4a4e-9a51-1f9e2d1c0a11";
    private const string CancelUrl = ReturnUrl + "?cancelled";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A create request as app-lib 8's <c>NetsPaymentProcessor.StartPayment</c> writes it: 2 lines, 25 % VAT, 1 250,00 NOK.</summary>
    private static JsonObject AppLibRequest(string? webhookUrl = null)
    {
        var request = JsonNode.Parse($$"""
        {
          "order": {
            "items": [
              { "reference": "0", "name": "Class 9 - Software", "quantity": 1, "unit": "stk", "unitPrice": 80000, "taxRate": 2500, "taxAmount": 20000, "grossTotalAmount": 100000, "netTotalAmount": 80000 },
              { "reference": "1", "name": "Class 42 - Services", "quantity": 1, "unit": "stk", "unitPrice": 20000, "taxRate": 2500, "taxAmount": 5000, "grossTotalAmount": 25000, "netTotalAmount": 20000 }
            ],
            "amount": 125000,
            "currency": "NOK",
            "reference": "order-4711"
          },
          "checkout": {
            "url": null,
            "integrationType": "HostedPaymentPage",
            "returnUrl": "{{ReturnUrl}}",
            "cancelUrl": "{{CancelUrl}}",
            "consumer": {
              "email": "payer@example.invalid",
              "phoneNumber": { "prefix": "+47", "number": "99999999" },
              "company": { "name": "Testbedrift AS", "contact": { "firstName": "Kari", "lastName": "Nordmann" } },
              "privatePerson": null,
              "shippingAddress": null,
              "billingAddress": null
            },
            "termsUrl": "https://example.invalid/terms",
            "merchantHandlesConsumerData": true,
            "consumerType": { "supportedTypes": ["B2B"] },
            "appearance": { "displayOptions": { "showMerchantName": true, "showOrderSummary": true } },
            "charge": true
          },
          "notifications": null,
          "paymentMethodsConfiguration": [{ "name": "Visa", "enabled": true }],
          "myReference": "0b4f7c1e-7c1e-4a4e-9a51-1f9e2d1c0a11"
        }
        """)!.AsObject();
        if (webhookUrl is not null)
        {
            request["notifications"] = new JsonObject
            {
                ["webHooks"] = new JsonArray(new JsonObject
                {
                    ["eventName"] = "payment.checkout.completed",
                    ["url"] = webhookUrl,
                    ["authorization"] = "0123456789abcdef0123456789abcdef",
                }),
            };
        }

        return request;
    }

    /// <summary>A client set up as app-lib's <c>NetsClient</c>: the base URL the runners give, the key as the scheme.</summary>
    private static HttpClient NetsClient(FrontDoor frontDoor)
    {
        var client = frontDoor.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("http://local.altinn.cloud:8000/localtest/api/nets/") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("localtest-nets-fake-key");
        client.DefaultRequestHeaders.Add("CommercePlatformTag", "Altinn 3");
        return client;
    }

    private static async Task<string> Create(HttpClient nets, JsonObject? request = null)
    {
        // app-lib: PostAsJsonAsync("/v1/payments", payment), an absolute path.
        using var response = await nets.PostAsJsonAsync("/v1/payments", request ?? AppLibRequest(), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["paymentId"]!.GetValue<string>();
    }

    private static async Task<JsonObject> Retrieve(HttpClient nets, string id)
    {
        using var response = await nets.GetAsync($"/v1/payments/{id}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["payment"]!.AsObject();
    }

    private static Task<HttpResponseMessage> Press(HttpClient client, string id, string action)
        => client.PostAsync($"{Api}/hostedpaymentpage/{id}/{action}", new FormUrlEncodedContent([new("language", "nb-NO")]), Ct);

    private static Task<HttpResponseMessage> Outcome(HttpClient client, string id, string outcome)
        => client.PostAsync($"{Api}/payments/{id}/outcome", new StringContent($$"""{"outcome": "{{outcome}}"}""", Encoding.UTF8, "application/json"), Ct);

    private static async Task<string> State(HttpClient client, string id)
        => JsonNode.Parse(await client.GetStringAsync($"{Api}/payments/{id}", Ct))!["state"]!.GetValue<string>();

    [Fact]
    public async Task CreateAnswersThePaymentIdAndTheHostedPageOnThePublicOrigin()
    {
        await using var frontDoor = new FrontDoor();
        using var nets = NetsClient(frontDoor);

        using var response = await nets.PostAsJsonAsync("/v1/payments", AppLibRequest(), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        var id = body["paymentId"]!.GetValue<string>();
        Assert.Matches("^[0-9a-f]{32}$", id);
        Assert.Equal($"http://local.altinn.cloud:8000/localtest/api/nets/hostedpaymentpage/?pid={id}", body["hostedPaymentPageUrl"]!.GetValue<string>());
    }

    [Fact]
    public async Task ACreatedPaymentIsNotChargedAndHasItsCheckoutUrl()
    {
        await using var frontDoor = new FrontDoor();
        using var nets = NetsClient(frontDoor);
        var id = await Create(nets);

        var payment = await Retrieve(nets, id);

        Assert.Equal(id, payment["paymentId"]!.GetValue<string>());
        Assert.Empty(payment["summary"]!.AsObject());
        Assert.Null(payment["charges"]);
        Assert.Null(payment["terminated"]);
        Assert.Equal($"http://local.altinn.cloud:8000/localtest/api/nets/hostedpaymentpage/?pid={id}", payment["checkout"]!["url"]!.GetValue<string>());
        Assert.Equal(CancelUrl, payment["checkout"]!["cancelUrl"]!.GetValue<string>());
        Assert.Equal(125000, payment["orderDetails"]!["amount"]!.GetValue<long>());
        Assert.Equal("NOK", payment["orderDetails"]!["currency"]!.GetValue<string>());
        Assert.Equal("order-4711", payment["orderDetails"]!["reference"]!.GetValue<string>());
        Assert.Equal("0b4f7c1e-7c1e-4a4e-9a51-1f9e2d1c0a11", payment["myReference"]!.GetValue<string>());
        // The consumer the app sent (merchantHandlesConsumerData), in the shape Nets answers it.
        Assert.Equal("Testbedrift AS", payment["consumer"]!["company"]!["name"]!.GetValue<string>());
        Assert.Equal("Kari", payment["consumer"]!["company"]!["contactDetails"]!["firstName"]!.GetValue<string>());
        Assert.Equal("payer@example.invalid", payment["consumer"]!["company"]!["contactDetails"]!["email"]!.GetValue<string>());
    }

    [Fact]
    public async Task EveryApiCallWithoutTheSecretKeyIs401()
    {
        await using var frontDoor = new FrontDoor();
        using var nets = NetsClient(frontDoor);
        var id = await Create(nets);
        using var anonymous = frontDoor.Client();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/v1/payments", AppLibRequest(), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/v1/payments/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsync($"{Api}/v1/payments/{id}/terminate", null, Ct)).StatusCode);
        Assert.Equal("created", await State(anonymous, id));
    }

    [Fact]
    public async Task TheApiAnswersAtThePrefixAndAtTheRootAsAppLibsPathsNeed()
    {
        await using var frontDoor = new FrontDoor();
        using var nets = NetsClient(frontDoor);
        var id = await Create(nets);

        // app-lib terminates with a relative path, which keeps the base URL's path: the prefix.
        using var terminated = await nets.PutAsync($"v1/payments/{id}/terminate", null, Ct);
        Assert.Equal(HttpStatusCode.NoContent, terminated.StatusCode);
        Assert.Equal("http://local.altinn.cloud:8000/localtest/api/nets/v1/payments/" + id + "/terminate", terminated.RequestMessage!.RequestUri!.ToString());
        // Retrieve at both.
        Assert.Equal(HttpStatusCode.OK, (await nets.GetAsync($"v1/payments/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await nets.GetAsync($"/v1/payments/{id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task CreateRefusesWhatNetsRefuses()
    {
        await using var frontDoor = new FrontDoor();
        using var nets = NetsClient(frontDoor);

        var wrongSum = AppLibRequest();
        wrongSum["order"]!["amount"] = 125001;
        var noTerms = AppLibRequest();
        noTerms["checkout"]!.AsObject().Remove("termsUrl");
        var embedded = AppLibRequest();
        embedded["checkout"]!["integrationType"] = "EmbeddedCheckout";
        var noItems = AppLibRequest();
        noItems["order"]!["items"] = new JsonArray();

        foreach (var (request, field) in new[] { (wrongSum, "order.amount"), (noTerms, "checkout.termsUrl"), (embedded, "checkout.integrationType"), (noItems, "order.items") })
        {
            using var response = await nets.PostAsJsonAsync("/v1/payments", request, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var errors = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["errors"]!.AsObject();
            Assert.True(errors.ContainsKey(field), $"{field} in {errors.ToJsonString()}");
        }

        using var notJson = await nets.PostAsync("/v1/payments", new StringContent("not json", Encoding.UTF8, "application/json"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, notJson.StatusCode);
    }

    [Fact]
    public async Task AnUnknownPaymentIs404Everywhere()
    {
        await using var frontDoor = new FrontDoor();
        using var nets = NetsClient(frontDoor);
        using var client = frontDoor.Client();
        const string unknown = "00000000000000000000000000000000";

        Assert.Equal(HttpStatusCode.NotFound, (await nets.GetAsync($"/v1/payments/{unknown}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await nets.PutAsync($"v1/payments/{unknown}/terminate", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Api}/payments/{unknown}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Outcome(client, unknown, "paid")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Api}/hostedpaymentpage/?pid={unknown}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Press(client, unknown, "pay")).StatusCode);
    }

    [Fact]
    public async Task ThePageShowsTheOrderAndTheButtons()
    {
        await using var frontDoor = new FrontDoor();
        using var nets = NetsClient(frontDoor);
        var id = await Create(nets);
        using var client = frontDoor.Client();

        using var response = await client.GetAsync($"{Api}/hostedpaymentpage/?pid={id}&language=nb-NO", Ct);
        var html = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("data-state=\"created\"", html);
        Assert.Contains("1,250.00 NOK", html);
        Assert.Contains("order-4711", html);
        Assert.Contains("Class 9 - Software", html);
        Assert.Contains("Class 42 - Services", html);
        Assert.Contains("Testbedrift AS", html);
        Assert.Contains("id=\"nets-pay\"", html);
        Assert.Contains("id=\"nets-cancel\"", html);
        Assert.Contains("id=\"nets-fail\"", html);
        Assert.Contains($"action=\"/localtest/api/nets/hostedpaymentpage/{id}/pay\"", html);
    }

    [Fact]
    public async Task PayingChargesTheFullAmountAndSendsTheBrowserToTheReturnUrlOnce()
    {
        await using var frontDoor = new FrontDoor();
        using var nets = NetsClient(frontDoor);
        var id = await Create(nets);
        using var client = frontDoor.Client();

        using var paid = await Press(client, id, "pay");

        Assert.Equal(HttpStatusCode.Redirect, paid.StatusCode);
        Assert.Equal(ReturnUrl, paid.Headers.Location!.OriginalString);
        var payment = await Retrieve(nets, id);
        Assert.Equal(125000, payment["summary"]!["chargedAmount"]!.GetValue<long>());
        Assert.Equal(125000, payment["summary"]!["reservedAmount"]!.GetValue<long>());
        Assert.Equal("CARD", payment["paymentDetails"]!["paymentType"]!.GetValue<string>());
        Assert.Equal("Visa", payment["paymentDetails"]!["paymentMethod"]!.GetValue<string>());
        var charge = Assert.Single(payment["charges"]!.AsArray())!;
        Assert.Equal(2, charge["orderItems"]!.AsArray().Count);

        // Again (a reload, a double click): the same redirect, no second charge.
        using var again = await Press(client, id, "pay");
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        Assert.Equal(ReturnUrl, again.Headers.Location!.OriginalString);
        var after = await Retrieve(nets, id);
        Assert.Equal(charge["chargeId"]!.GetValue<string>(), Assert.Single(after["charges"]!.AsArray())!["chargeId"]!.GetValue<string>());
        // Once paid, the page has no buttons, only the way back.
        var html = await client.GetStringAsync($"{Api}/hostedpaymentpage/?pid={id}", Ct);
        Assert.DoesNotContain("id=\"nets-pay\"", html);
        Assert.Contains("id=\"nets-return\"", html);
    }

    [Fact]
    public async Task CancellingSendsTheBrowserToTheCancelUrlAndChargesNothingAndThePayerMayStillPay()
    {
        await using var frontDoor = new FrontDoor();
        using var nets = NetsClient(frontDoor);
        var id = await Create(nets);
        using var client = frontDoor.Client();

        using var cancelled = await Press(client, id, "cancel");

        Assert.Equal(HttpStatusCode.Redirect, cancelled.StatusCode);
        Assert.Equal(CancelUrl, cancelled.Headers.Location!.OriginalString);
        Assert.Equal("cancelled", await State(client, id));
        var payment = await Retrieve(nets, id);
        Assert.Empty(payment["summary"]!.AsObject());
        Assert.Null(payment["charges"]);
        Assert.Equal(HttpStatusCode.Redirect, (await Press(client, id, "cancel")).StatusCode);

        Assert.Equal(HttpStatusCode.Redirect, (await Press(client, id, "pay")).StatusCode);
        Assert.Equal("paid", await State(client, id));
        Assert.Equal(HttpStatusCode.Conflict, (await Press(client, id, "cancel")).StatusCode);
    }

    [Fact]
    public async Task ADeclinedCardKeepsThePayerOnThePage()
    {
        await using var frontDoor = new FrontDoor();
        using var nets = NetsClient(frontDoor);
        var id = await Create(nets);
        using var client = frontDoor.Client();

        using var failed = await Press(client, id, "fail");

        Assert.Equal(HttpStatusCode.OK, failed.StatusCode);
        var html = await failed.Content.ReadAsStringAsync(Ct);
        Assert.Contains("id=\"nets-notice\"", html);
        Assert.Contains("data-state=\"failed\"", html);
        Assert.Contains("id=\"nets-pay\"", html);
        Assert.Empty((await Retrieve(nets, id))["summary"]!.AsObject());
    }

    [Fact]
    public async Task TerminatingIsFinalAndIdempotentAndRefusedOncePaid()
    {
        await using var frontDoor = new FrontDoor();
        using var nets = NetsClient(frontDoor);
        using var client = frontDoor.Client();
        var id = await Create(nets);

        Assert.Equal(HttpStatusCode.NoContent, (await nets.PutAsync($"v1/payments/{id}/terminate", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await nets.PutAsync($"v1/payments/{id}/terminate", null, Ct)).StatusCode);
        Assert.NotNull((await Retrieve(nets, id))["terminated"]);
        Assert.Equal(HttpStatusCode.Conflict, (await Press(client, id, "pay")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Outcome(client, id, "paid")).StatusCode);
        Assert.Equal("terminated", await State(client, id));

        var paidId = await Create(nets);
        Assert.Equal(HttpStatusCode.OK, (await Outcome(client, paidId, "paid")).StatusCode);
        using var refused = await nets.PutAsync($"v1/payments/{paidId}/terminate", null, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.NotNull(JsonNode.Parse(await refused.Content.ReadAsStringAsync(Ct))!["errors"]);
        Assert.Equal("paid", await State(client, paidId));
    }

    [Fact]
    public async Task TheInspectionApiShowsWhatTheAppSentAndSetsTheOutcome()
    {
        await using var frontDoor = new FrontDoor();
        using var nets = NetsClient(frontDoor);
        using var client = frontDoor.Client();
        var id = await Create(nets);

        using var paid = await Outcome(client, id, "paid");
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        var view = JsonNode.Parse(await paid.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal("paid", view["state"]!.GetValue<string>());
        Assert.Equal(125000, view["amount"]!.GetValue<long>());
        Assert.Equal("NOK", view["currency"]!.GetValue<string>());
        Assert.Equal("order-4711", view["reference"]!.GetValue<string>());
        Assert.Equal(["Class 9 - Software", "Class 42 - Services"], view["orderLines"]!.AsArray().Select(l => l!["name"]!.GetValue<string>()));
        Assert.Equal(ReturnUrl, view["returnUrl"]!.GetValue<string>());
        Assert.NotNull(view["charged"]);
        Assert.Equal(["created", "paid"], view["events"]!.AsArray().Select(e => e!["state"]!.GetValue<string>()));
        Assert.Equal("api", view["events"]![1]!["source"]!.GetValue<string>());
        Assert.Equal("https://example.invalid/terms", view["request"]!["checkout"]!["termsUrl"]!.GetValue<string>());
        // The same outcome again is no change; another is a conflict; an unknown one a 400.
        Assert.Equal(HttpStatusCode.OK, (await Outcome(client, id, "paid")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Outcome(client, id, "cancelled")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Outcome(client, id, "refunded")).StatusCode);
        // The app's GET sees it paid.
        Assert.Equal(125000, (await Retrieve(nets, id))["summary"]!["chargedAmount"]!.GetValue<long>());

        var list = JsonNode.Parse(await client.GetStringAsync($"{Api}/payments", Ct))!.AsArray();
        Assert.Contains(list, p => p!["paymentId"]!.GetValue<string>() == id);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Api}/payments", Ct)).StatusCode);
        Assert.Empty(JsonNode.Parse(await client.GetStringAsync($"{Api}/payments", Ct))!.AsArray());
        Assert.Equal(HttpStatusCode.NotFound, (await nets.GetAsync($"/v1/payments/{id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task TheStateLivesInTheProcessNotInTheHost()
    {
        string id;
        await using (var first = new FrontDoor())
        {
            using var nets = NetsClient(first);
            id = await Create(nets);
        }

        // Another host in the same process (as a restarted app would not be): the global store still has it.
        await using var second = new FrontDoor();
        using var client = second.Client();
        Assert.Equal("created", await State(client, id));
        Assert.Same(NetsState.Payments.Get(id), NetsState.Payments.Get(id));
    }

    [Fact]
    public async Task ConcurrentPaymentsChargeOnce()
    {
        var payment = NetsState.Payments.Create(AppLibRequest(), "http://local.altinn.cloud:8000/localtest/api/nets/hostedpaymentpage/");

        var results = await Task.WhenAll(Enumerable.Range(0, 32).Select(i => Task.Run(() => i % 2 == 0 ? payment.Pay("test") : payment.Cancel("test"), Ct)));

        // Whichever came first wins; a payment that is paid is never cancelled after.
        Assert.InRange(results.Count(r => r == NetsTransition.Changed), 1, 2);
        if (payment.State == NetsPaymentState.Paid)
        {
            Assert.Single(payment.Events, e => e.State == "paid");
        }

        Assert.Equal(payment.Events.Count - 1, results.Count(r => r == NetsTransition.Changed));
    }

    [Fact]
    public async Task PayingDeliversTheCheckoutCompletedWebhookWithItsAuthorization()
    {
        var received = new TaskCompletionSource<FakeServer.Recorded>(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeServer? listener = null;
        listener = await FakeServer.Start(context =>
        {
            received.TrySetResult(listener!.Requests.Last());
            context.Response.StatusCode = 200;
            return Task.CompletedTask;
        });
        await using var _ = listener;
        await using var frontDoor = new FrontDoor();
        using var nets = NetsClient(frontDoor);
        using var client = frontDoor.Client();
        var id = await Create(nets, AppLibRequest(listener.Origin + "/ttd/payapp/instances/501337/0b4f7c1e/payment/nets-webhook-listener"));

        Assert.Equal(HttpStatusCode.Redirect, (await Press(client, id, "pay")).StatusCode);

        var call = await received.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal("POST /ttd/payapp/instances/501337/0b4f7c1e/payment/nets-webhook-listener", call.Call);
        Assert.Equal("0123456789abcdef0123456789abcdef", call.Authorization);
        var body = JsonNode.Parse(call.Body)!;
        Assert.Equal("payment.checkout.completed", body["event"]!.GetValue<string>());
        Assert.Equal(id, body["data"]!["paymentId"]!.GetValue<string>());
        // The inspection API records the delivery and hides the secret.
        JsonNode view;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        do
        {
            view = JsonNode.Parse(await client.GetStringAsync($"{Api}/payments/{id}", Ct))!;
        }
        while (view["webhookDeliveries"]!.AsArray().Count == 0 && DateTime.UtcNow < deadline);
        Assert.Equal(200, Assert.Single(view["webhookDeliveries"]!.AsArray())!["status"]!.GetValue<int>());
        Assert.Equal("(hidden)", view["request"]!["notifications"]!["webHooks"]![0]!["authorization"]!.GetValue<string>());
        Assert.DoesNotContain("0123456789abcdef0123456789abcdef", view.ToJsonString());
    }

    [Theory]
    [InlineData("http://local.altinn.cloud:8000/ttd/payapp/instances/501337/0b4f7c1e/payment/nets-webhook-listener?x=1", "http://127.0.0.1:8080/ttd/payapp/instances/501337/0b4f7c1e/payment/nets-webhook-listener?x=1", "local.altinn.cloud:8000")]
    [InlineData("http://LOCAL.altinn.cloud:8000/hook", "http://127.0.0.1:8080/hook", "local.altinn.cloud:8000")]
    [InlineData("http://pdf.local.altinn.cloud:8000/hook", "http://127.0.0.1:8080/hook", "pdf.local.altinn.cloud:8000")]
    [InlineData("http://local.altinn.cloud:9000/hook", "http://local.altinn.cloud:9000/hook", null)]
    [InlineData("http://host.docker.internal:8000/hook", "http://host.docker.internal:8000/hook", null)]
    [InlineData("http://notlocal.altinn.cloud:8000/hook", "http://notlocal.altinn.cloud:8000/hook", null)]
    public void AWebhookOnThePublicOriginGoesToTheFrontDoorsOwnListener(string url, string target, string? host)
    {
        // From inside the front door's container the public origin (host gateway, published port) leads back to the
        // container itself, which Podman does not hairpin: the delivery timed out on the stack.
        var settings = new LocaltestSettings("http://local.altinn.cloud:8000/", "/certs/x.pfx");

        var (routed, hostHeader) = NetsWebhooks.Route(new Uri(url), settings, "http://127.0.0.1:8080");

        Assert.Equal(target, routed.ToString());
        Assert.Equal(host, hostHeader?.ToLowerInvariant());
    }

    [Fact]
    public void WithoutAnOwnListenerAWebhookGoesWhereTheAppSaid()
    {
        var settings = new LocaltestSettings("http://local.altinn.cloud:8000/", "/certs/x.pfx");

        var (routed, host) = NetsWebhooks.Route(new Uri("http://local.altinn.cloud:8000/hook"), settings, null);

        Assert.Equal("http://local.altinn.cloud:8000/hook", routed.ToString());
        Assert.Null(host);
    }

    [Fact]
    public async Task NoAppCanBeRegisteredAtTheRootSegmentTheApiUses()
    {
        await using var frontDoor = new FrontDoor();
        using var client = frontDoor.Client();

        using var response = await client.PutAsJsonAsync("/localtest/api/apps/v1/payments", new { url = "http://host.docker.internal:5005" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
