using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Localtest.Nets;

/// <summary>
/// A fake Nets Easy (Nexi Checkout) under <c>localtest/api/nets/</c>: the part of the Payment API v1 that app-lib's
/// <c>NetsPaymentProcessor</c> calls (create, retrieve, terminate), the hosted payment page the app sends the browser
/// to, and an inspection API for tests. The app is unchanged: the runners point <c>NetsPaymentSettings:BaseUrl</c> here
/// and give it a placeholder <c>SecretApiKey</c>. State is the process-wide <see cref="NetsState.Payments"/>. Anonymous
/// but for the API's <c>Authorization</c> header, which must be non-empty (any key is accepted, and none is logged).
/// </summary>
public static class NetsApi
{
    /// <summary>The fake's prefix on the public origin, and what the runners give the app as its Nets base URL.</summary>
    public const string Prefix = "/localtest/api/nets";

    /// <summary>The hosted payment page, below <see cref="Prefix"/>.</summary>
    public const string HostedPaymentPagePath = "/hostedpaymentpage/";

    /// <summary>
    /// The org segment the API answers at on the root as well (<c>/v1/payments</c>), which no app can be registered
    /// under: app-lib's client posts and gets with an absolute path (<c>"/v1/payments"</c>), which drops the base URL's
    /// path, and terminates with a relative one (<c>"v1/payments/{id}/terminate"</c>), which keeps it. So the fake
    /// answers at both until app-lib joins its paths relatively (TODO.md, the Nets fake's task).
    /// </summary>
    public const string RootSegment = "v1";

    public static void Map(WebApplication app)
    {
        // The Payment API, at the prefix and at the root (RootSegment says why).
        MapPaymentApi(app.MapGroup(Prefix));
        MapPaymentApi(app.MapGroup(string.Empty));

        var api = app.MapGroup(Prefix);
        api.MapGet(HostedPaymentPagePath, (HttpRequest request) =>
        {
            var id = request.Query["pid"].ToString();
            return NetsState.Payments.Get(id) is { } payment
                ? Page(payment, request.Query["language"].ToString(), notice: null, statusCode: 200)
                : Results.Content(HostedPaymentPage.Unknown(id), "text/html; charset=utf-8", statusCode: 404);
        });
        api.MapPost(HostedPaymentPagePath + "{paymentId}/{action}", async Task<IResult> (string paymentId, string action, HttpRequest request, NetsWebhooks webhooks) =>
        {
            if (NetsState.Payments.Get(paymentId) is not { } payment)
            {
                return Results.Content(HostedPaymentPage.Unknown(paymentId), "text/html; charset=utf-8", statusCode: 404);
            }

            var language = request.HasFormContentType ? (await request.ReadFormAsync(request.HttpContext.RequestAborted))["language"].ToString() : string.Empty;
            switch (action)
            {
                case "pay":
                    var paid = payment.Pay("page");
                    if (paid == NetsTransition.Conflict)
                    {
                        return Page(payment, language, "This payment is terminated and cannot be paid.", 409);
                    }

                    if (paid == NetsTransition.Changed)
                    {
                        webhooks.Send(payment, ["payment.checkout.completed", "payment.charge.created.v2"]);
                    }

                    // Back to the app, as Nets sends the browser to returnUrl once the payment is completed.
                    return Results.Redirect(payment.ReturnUrl!, permanent: false);
                case "cancel":
                    if (payment.CancelUrl is null)
                    {
                        return Page(payment, language, "The app sent no cancelUrl, so this payment cannot be cancelled here (Nets shows no cancel link then).", 400);
                    }

                    return payment.Cancel("page") == NetsTransition.Conflict
                        ? Page(payment, language, $"This payment is {NetsPayment.Name(payment.State)} and cannot be cancelled.", 409)
                        : Results.Redirect(payment.CancelUrl, permanent: false);
                case "fail":
                    // A declined card: the payer stays on the page, as at Nets, and may pay again or cancel.
                    return payment.Fail("page") == NetsTransition.Conflict
                        ? Page(payment, language, $"This payment is {NetsPayment.Name(payment.State)}; the attempt was not recorded.", 409)
                        : Page(payment, language, "The payment was declined (simulated). Pay again, or cancel.", 200);
                default:
                    return Results.NotFound($"Unknown action {action}: pay, cancel or fail.");
            }
        });

        // The inspection API for tests: what the app sent, and the outcome without the page.
        api.MapGet("/payments", () => Json(new JsonArray([.. NetsState.Payments.All().Select(p => (JsonNode)View(p))])));
        api.MapGet("/payments/{paymentId}", (string paymentId) =>
            NetsState.Payments.Get(paymentId) is { } payment ? Json(View(payment)) : NotFound(paymentId));
        api.MapPost("/payments/{paymentId}/outcome", async Task<IResult> (string paymentId, HttpRequest request, NetsWebhooks webhooks) =>
        {
            if (NetsState.Payments.Get(paymentId) is not { } payment)
            {
                return NotFound(paymentId);
            }

            var outcome = (await ReadObject(request))?["outcome"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
            var result = outcome switch
            {
                "paid" => payment.Pay("api"),
                "cancelled" => payment.Cancel("api"),
                "failed" => payment.Fail("api"),
                _ => (NetsTransition?)null,
            };
            if (result is null)
            {
                return Results.Problem(
                    "The body is {\"outcome\": \"paid\"}, \"cancelled\" or \"failed\". A terminated payment is the app's (PUT v1/payments/{id}/terminate).",
                    statusCode: 400,
                    title: "Unknown outcome");
            }

            if (result == NetsTransition.Conflict)
            {
                return Results.Problem(
                    $"Payment {payment.Id} is {NetsPayment.Name(payment.State)}; it cannot become {outcome}.",
                    statusCode: 409,
                    title: "Not allowed in this state");
            }

            if (result == NetsTransition.Changed && outcome == "paid")
            {
                webhooks.Send(payment, ["payment.checkout.completed", "payment.charge.created.v2"]);
            }

            return Json(View(payment));
        });
        api.MapDelete("/payments", () =>
        {
            NetsState.Payments.Clear();
            return Results.NoContent();
        });
    }

    private static void MapPaymentApi(RouteGroupBuilder group)
    {
        group.MapPost("/v1/payments", async Task<IResult> (HttpRequest request, LocaltestSettings settings, NetsWebhooks webhooks) =>
        {
            if (Unauthorized(request) is { } unauthorized)
            {
                return unauthorized;
            }

            var body = await ReadObject(request);
            var errors = body is null ? new() { ["body"] = ["The body must be a JSON object."] } : Validate(body);
            if (errors.Count > 0)
            {
                return Errors(errors);
            }

            var payment = NetsState.Payments.Create(body!, settings.PlatformEndpoint.TrimEnd('/') + Prefix + HostedPaymentPagePath);
            webhooks.Send(payment, ["payment.created"]);
            return Json(new JsonObject
            {
                ["paymentId"] = payment.Id,
                ["hostedPaymentPageUrl"] = PageUrl(payment),
            }, StatusCodes.Status201Created);
        });

        group.MapGet("/v1/payments/{paymentId}", (string paymentId, HttpRequest request) =>
        {
            if (Unauthorized(request) is { } unauthorized)
            {
                return unauthorized;
            }

            return NetsState.Payments.Get(paymentId) is { } payment
                ? Json(new JsonObject { ["payment"] = NetsPaymentJson(payment) })
                : NotFound(paymentId);
        });

        group.MapPut("/v1/payments/{paymentId}/terminate", (string paymentId, HttpRequest request) =>
        {
            if (Unauthorized(request) is { } unauthorized)
            {
                return unauthorized;
            }

            if (NetsState.Payments.Get(paymentId) is not { } payment)
            {
                return NotFound(paymentId);
            }

            // Nets terminates only a checkout that has not completed; a charged payment is refunded instead.
            return payment.Terminate("nets-api") == NetsTransition.Conflict
                ? Errors(new() { ["paymentId"] = [$"Payment {payment.Id} is {NetsPayment.Name(payment.State)} and cannot be terminated."] })
                : Results.NoContent();
        });
    }

    /// <summary>The hosted page's address for a payment, as <c>hostedPaymentPageUrl</c> and <c>checkout.url</c>.</summary>
    public static string PageUrl(NetsPayment payment) => payment.HostedPaymentPageUrl + "?pid=" + payment.Id;

    /// <summary>
    /// Nets refuses a request without its secret key (<c>Authorization: &lt;key&gt;</c>, no scheme) with 401. Any
    /// non-empty key is accepted here; it is never logged or kept.
    /// </summary>
    private static IResult? Unauthorized(HttpRequest request)
        => string.IsNullOrWhiteSpace(request.Headers.Authorization.ToString())
            ? Results.Text("{\"message\":\"Unauthorized: the Authorization header must be the secret API key.\"}", "application/json", statusCode: 401)
            : null;

    /// <summary>
    /// What Nets checks of a create request that the app depends on, with Nets' rules: an order with at least one item,
    /// an amount that is the sum of the items' <c>grossTotalAmount</c>, a currency, and a hosted-page checkout with
    /// <c>termsUrl</c> and <c>returnUrl</c>. The fake serves the hosted payment page only (app-lib asks for nothing else).
    /// </summary>
    internal static Dictionary<string, List<string>> Validate(JsonObject body)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        void Add(string field, string message)
        {
            if (!errors.TryGetValue(field, out var list))
            {
                errors[field] = list = [];
            }

            list.Add(message);
        }

        if (body["order"] is not JsonObject order)
        {
            Add("order", "The order is required.");
        }
        else
        {
            var amount = Integer(order["amount"]);
            if (amount is not > 0)
            {
                Add("order.amount", "The amount must be a positive integer, in the currency's lowest unit.");
            }

            if (order["currency"] is not JsonValue currency || !currency.TryGetValue<string>(out var code) || code.Length != 3)
            {
                Add("order.currency", "The currency must be a three-letter ISO 4217 code.");
            }

            if (order["items"] is not JsonArray { Count: > 0 } items)
            {
                Add("order.items", "At least one order item is required.");
            }
            else
            {
                long sum = 0;
                for (var i = 0; i < items.Count; i++)
                {
                    if (items[i] is not JsonObject item)
                    {
                        Add($"order.items[{i}]", "An order item must be an object.");
                        continue;
                    }

                    foreach (var field in new[] { "reference", "name", "unit" })
                    {
                        if (item[field] is not JsonValue v || !v.TryGetValue<string>(out var s) || s.Length == 0)
                        {
                            Add($"order.items[{i}].{field}", $"The {field} is required.");
                        }
                    }

                    if (item["quantity"] is not JsonValue q || q.GetValueKind() != JsonValueKind.Number)
                    {
                        Add($"order.items[{i}].quantity", "The quantity is required.");
                    }

                    foreach (var field in new[] { "unitPrice", "grossTotalAmount", "netTotalAmount" })
                    {
                        if (Integer(item[field]) is null)
                        {
                            Add($"order.items[{i}].{field}", $"The {field} must be an integer.");
                        }
                    }

                    sum += Integer(item["grossTotalAmount"]) ?? 0;
                }

                if (amount is > 0 && sum != amount)
                {
                    Add("order.amount", $"The amount ({amount}) must match the sum of the order items' grossTotalAmount ({sum}).");
                }
            }
        }

        if (body["checkout"] is not JsonObject checkout)
        {
            Add("checkout", "The checkout is required.");
        }
        else
        {
            if (Text(checkout["integrationType"]) != "HostedPaymentPage")
            {
                Add("checkout.integrationType", "localtest's Nets serves the hosted payment page only: integrationType must be HostedPaymentPage.");
            }

            if (!IsHttpUrl(Text(checkout["termsUrl"])))
            {
                Add("checkout.termsUrl", "The termsUrl is required, an absolute http(s) URL.");
            }

            if (!IsHttpUrl(Text(checkout["returnUrl"])))
            {
                Add("checkout.returnUrl", "The returnUrl is required for the hosted payment page, an absolute http(s) URL.");
            }

            if (checkout["cancelUrl"] is not null && Text(checkout["cancelUrl"]) is { } cancel && !IsHttpUrl(cancel))
            {
                Add("checkout.cancelUrl", "The cancelUrl must be an absolute http(s) URL.");
            }
        }

        return errors;
    }

    /// <summary>
    /// <c>GET v1/payments/{id}</c>'s <c>payment</c>, in Nets' field names. app-lib reads <c>summary.chargedAmount</c>
    /// (more than 0 is paid), <c>checkout.url</c> (required), <c>consumer</c>, <c>paymentDetails</c>, <c>created</c> and
    /// <c>charges[0].created</c>.
    /// </summary>
    internal static JsonObject NetsPaymentJson(NetsPayment payment)
    {
        var state = payment.Snapshot();
        var paid = state.State == NetsPaymentState.Paid;
        var summary = new JsonObject();
        var paymentDetails = new JsonObject { ["invoiceDetails"] = new JsonObject(), ["cardDetails"] = new JsonObject() };
        if (paid)
        {
            summary["reservedAmount"] = payment.Amount;
            summary["chargedAmount"] = payment.Amount;
            // Nets' test card, as its test environment shows it.
            paymentDetails["paymentType"] = "CARD";
            paymentDetails["paymentMethod"] = "Visa";
            paymentDetails["cardDetails"] = new JsonObject { ["maskedPan"] = "492500******0004", ["expiryDate"] = "1230" };
        }

        var json = new JsonObject
        {
            ["paymentId"] = payment.Id,
            ["summary"] = summary,
            ["consumer"] = Consumer(payment.Request["checkout"]?["consumer"] as JsonObject),
            ["paymentDetails"] = paymentDetails,
            ["orderDetails"] = new JsonObject
            {
                ["amount"] = payment.Amount,
                ["currency"] = payment.Currency,
                ["reference"] = payment.Reference,
            },
            ["checkout"] = new JsonObject { ["url"] = PageUrl(payment), ["cancelUrl"] = payment.CancelUrl },
            ["created"] = NetsPayment.Timestamp(payment.Created),
            ["myReference"] = payment.MyReference,
        };
        if (paid)
        {
            json["charges"] = new JsonArray(new JsonObject
            {
                ["chargeId"] = state.ChargeId,
                ["amount"] = payment.Amount,
                ["created"] = NetsPayment.Timestamp(state.Charged!.Value),
                ["orderItems"] = payment.Items.DeepClone(),
            });
        }

        if (state.Terminated is { } terminated)
        {
            json["terminated"] = NetsPayment.Timestamp(terminated);
        }

        return json;
    }

    /// <summary>
    /// The consumer as Nets answers it, from the consumer the app sent (<c>checkout.consumer</c>, with
    /// <c>merchantHandlesConsumerData</c>): a company's <c>contact</c> becomes <c>contactDetails</c>, and the email and
    /// phone number go to the person or the company's contact. Without one, an empty consumer: on the real page the payer
    /// types it.
    /// </summary>
    private static JsonObject Consumer(JsonObject? sent)
    {
        var consumer = new JsonObject();
        if (sent is null)
        {
            return consumer;
        }

        if (sent["shippingAddress"] is JsonObject shipping)
        {
            consumer["shippingAddress"] = shipping.DeepClone();
        }

        if (sent["billingAddress"] is JsonObject billing)
        {
            consumer["billingAddress"] = billing.DeepClone();
        }

        if (sent["company"] is JsonObject company)
        {
            var contact = company["contact"] as JsonObject;
            consumer["company"] = new JsonObject
            {
                ["name"] = company["name"]?.DeepClone(),
                ["registrationNumber"] = company["registrationNumber"]?.DeepClone(),
                ["contactDetails"] = new JsonObject
                {
                    ["firstName"] = contact?["firstName"]?.DeepClone(),
                    ["lastName"] = contact?["lastName"]?.DeepClone(),
                    ["email"] = sent["email"]?.DeepClone(),
                    ["phoneNumber"] = sent["phoneNumber"]?.DeepClone(),
                },
            };
        }

        if (sent["privatePerson"] is JsonObject person)
        {
            consumer["privatePerson"] = new JsonObject
            {
                ["firstName"] = person["firstName"]?.DeepClone(),
                ["lastName"] = person["lastName"]?.DeepClone(),
                ["email"] = sent["email"]?.DeepClone(),
                ["phoneNumber"] = sent["phoneNumber"]?.DeepClone(),
            };
        }

        return consumer;
    }

    /// <summary>The inspection API's view of a payment: the state and what a test asserts on.</summary>
    internal static JsonObject View(NetsPayment payment)
    {
        var state = payment.Snapshot();
        var request = (JsonObject)payment.Request.DeepClone();
        // The webhooks' Authorization is the app's shared secret for its callback: not shown.
        if (request["notifications"]?["webHooks"] is JsonArray hooks)
        {
            foreach (var hook in hooks.OfType<JsonObject>())
            {
                if (hook.ContainsKey("authorization"))
                {
                    hook["authorization"] = "(hidden)";
                }
            }
        }

        return new JsonObject
        {
            ["paymentId"] = payment.Id,
            ["state"] = NetsPayment.Name(state.State),
            ["created"] = NetsPayment.Timestamp(payment.Created),
            ["charged"] = state.Charged is { } charged ? NetsPayment.Timestamp(charged) : null,
            ["terminated"] = state.Terminated is { } terminated ? NetsPayment.Timestamp(terminated) : null,
            ["amount"] = payment.Amount,
            ["currency"] = payment.Currency,
            ["reference"] = payment.Reference,
            ["myReference"] = payment.MyReference,
            ["orderLines"] = payment.Items.DeepClone(),
            ["returnUrl"] = payment.ReturnUrl,
            ["cancelUrl"] = payment.CancelUrl,
            ["termsUrl"] = payment.TermsUrl,
            ["hostedPaymentPageUrl"] = PageUrl(payment),
            ["events"] = new JsonArray([.. payment.Events.Select(e => (JsonNode)new JsonObject
            {
                ["at"] = NetsPayment.Timestamp(e.At),
                ["state"] = e.State,
                ["source"] = e.Source,
            })]),
            ["webhookDeliveries"] = new JsonArray([.. payment.Deliveries.Select(d => (JsonNode)new JsonObject
            {
                ["at"] = NetsPayment.Timestamp(d.At),
                ["event"] = d.EventName,
                ["url"] = d.Url,
                ["status"] = d.Status,
                ["error"] = d.Error,
            })]),
            ["request"] = request,
        };
    }

    private static IResult Page(NetsPayment payment, string language, string? notice, int statusCode)
        => Results.Content(HostedPaymentPage.Render(payment, language, notice), "text/html; charset=utf-8", statusCode: statusCode);

    private static IResult Json(JsonNode node, int statusCode = StatusCodes.Status200OK)
        => Results.Text(node.ToJsonString(Indented), "application/json; charset=utf-8", statusCode: statusCode);

    private static IResult NotFound(string paymentId)
        => Results.Text(new JsonObject { ["message"] = $"No payment {paymentId}.", ["code"] = "404", ["source"] = "localtest" }.ToJsonString(), "application/json", statusCode: 404);

    /// <summary>Nets' 400: <c>{"errors": {"field": ["message"]}}</c>.</summary>
    private static IResult Errors(Dictionary<string, List<string>> errors)
    {
        var json = new JsonObject();
        foreach (var (field, messages) in errors)
        {
            json[field] = new JsonArray([.. messages.Select(m => (JsonNode)m)]);
        }

        return Json(new JsonObject { ["errors"] = json }, StatusCodes.Status400BadRequest);
    }

    private static async Task<JsonObject?> ReadObject(HttpRequest request)
    {
        try
        {
            return await JsonNode.ParseAsync(request.Body, cancellationToken: request.HttpContext.RequestAborted) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static long? Integer(JsonNode? node)
        => node is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.TryGetValue<long>(out var number) ? number : null;

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static bool IsHttpUrl(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>An amount in the lowest unit (øre) as the page shows it: <c>1,234.50 NOK</c>.</summary>
    internal static string Money(long amount, string? currency)
        => (amount / 100m).ToString("N2", CultureInfo.InvariantCulture) + (currency is { Length: > 0 } ? " " + currency : string.Empty);
}
