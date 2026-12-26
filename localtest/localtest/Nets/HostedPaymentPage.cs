using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Localtest.Nets;

/// <summary>
/// The fake's hosted payment page: the order as the app sent it, and three buttons a person or a browser test presses,
/// with stable ids: <c>#nets-pay</c> (charges the payment and sends the browser to <c>returnUrl</c>),
/// <c>#nets-cancel</c> (to <c>cancelUrl</c>; only when the app sent one, as Nets shows a cancel link only then) and
/// <c>#nets-fail</c> (a declined card: the page again, with a notice). The state is in <c>#nets-state</c>
/// (<c>data-state</c>). Plain HTML, the look of the front door's other pages.
/// </summary>
internal static class HostedPaymentPage
{
    private const string Style =
        "<style>body{font-family:system-ui,sans-serif;max-width:720px;margin:40px auto;padding:0 16px}"
        + "table{border-collapse:collapse;width:100%;margin:12px 0}th,td{text-align:left;padding:4px 8px;border-bottom:1px solid #ddd}"
        + "td.n,th.n{text-align:right}dl{display:grid;grid-template-columns:max-content 1fr;gap:4px 16px}dt{font-weight:600}"
        + ".buttons{display:flex;gap:12px;flex-wrap:wrap;margin-top:18px}.buttons form{margin:0}button{padding:8px 18px}"
        + ".notice{color:#a00}.state{font-weight:600}.muted{color:#555;font-size:.9em}</style>";

    public static string Render(NetsPayment payment, string language, string? notice)
    {
        var state = payment.Snapshot().State;
        var html = new StringBuilder();
        html.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">")
            .Append("<title>Pay with localtest's Nets</title>").Append(Style).Append("</head><body>")
            .Append("<h1>Pay with localtest's Nets</h1>")
            .Append("<p>A fake of Nets Easy's hosted payment page. No card is asked for and no money moves: choose the outcome.</p>");
        if (notice is { Length: > 0 })
        {
            html.Append("<p class=\"notice\" id=\"nets-notice\">").Append(Encode(notice)).Append("</p>");
        }

        html.Append("<p>State: <span class=\"state\" id=\"nets-state\" data-state=\"").Append(NetsPayment.Name(state)).Append("\">")
            .Append(Encode(NetsPayment.Name(state))).Append("</span></p>");

        html.Append("<dl>")
            .Append("<dt>Amount</dt><dd id=\"nets-amount\">").Append(Encode(NetsApi.Money(payment.Amount, payment.Currency))).Append("</dd>")
            .Append("<dt>Order reference</dt><dd id=\"nets-reference\">").Append(Encode(payment.Reference ?? "(none)")).Append("</dd>")
            .Append("<dt>Merchant reference</dt><dd>").Append(Encode(payment.MyReference ?? "(none)")).Append("</dd>")
            .Append("<dt>Payment id</dt><dd><code>").Append(Encode(payment.Id)).Append("</code></dd>");
        if (Payer(payment.Request["checkout"]?["consumer"] as JsonObject) is { } payer)
        {
            html.Append("<dt>Payer</dt><dd>").Append(Encode(payer)).Append("</dd>");
        }

        html.Append("</dl>");

        html.Append("<table id=\"nets-order-lines\"><thead><tr><th>Item</th><th class=\"n\">Quantity</th><th class=\"n\">Unit price</th><th class=\"n\">VAT</th><th class=\"n\">Total</th></tr></thead><tbody>");
        foreach (var item in payment.Items.OfType<JsonObject>())
        {
            var taxRate = Number(item["taxRate"]);
            html.Append("<tr><td>").Append(Encode(Text(item["name"]) ?? string.Empty)).Append("</td><td class=\"n\">")
                .Append(Encode(item["quantity"]?.ToJsonString() ?? string.Empty)).Append(' ').Append(Encode(Text(item["unit"]) ?? string.Empty))
                .Append("</td><td class=\"n\">").Append(Encode(NetsApi.Money(Number(item["unitPrice"]), null)))
                .Append("</td><td class=\"n\">").Append(Encode((taxRate / 100m).ToString("0.##", CultureInfo.InvariantCulture))).Append(" %")
                .Append("</td><td class=\"n\">").Append(Encode(NetsApi.Money(Number(item["grossTotalAmount"]), null))).Append("</td></tr>");
        }

        html.Append("</tbody><tfoot><tr><th colspan=\"4\">Total</th><th class=\"n\">").Append(Encode(NetsApi.Money(payment.Amount, payment.Currency)))
            .Append("</th></tr></tfoot></table>");

        if (payment.TermsUrl is { } terms)
        {
            html.Append("<p><a href=\"").Append(Encode(terms)).Append("\" target=\"_blank\" rel=\"noopener\">Terms</a></p>");
        }

        var action = NetsApi.Prefix + NetsApi.HostedPaymentPagePath + Uri.EscapeDataString(payment.Id) + "/";
        switch (state)
        {
            case NetsPaymentState.Paid:
                html.Append("<p>This payment is paid.</p><p><a id=\"nets-return\" href=\"").Append(Encode(payment.ReturnUrl ?? "/")).Append("\">Back to the service</a></p>");
                break;
            case NetsPaymentState.Terminated:
                html.Append("<p>The service terminated this payment. Start the payment again from the service.</p>");
                if (payment.CancelUrl is { } back)
                {
                    html.Append("<p><a id=\"nets-return\" href=\"").Append(Encode(back)).Append("\">Back to the service</a></p>");
                }

                break;
            default:
                html.Append("<div class=\"buttons\">");
                Button(html, action + "pay", "nets-pay", "Pay " + NetsApi.Money(payment.Amount, payment.Currency), language);
                if (payment.CancelUrl is not null)
                {
                    Button(html, action + "cancel", "nets-cancel", "Cancel payment", language);
                }

                Button(html, action + "fail", "nets-fail", "Simulate a declined card", language);
                html.Append("</div>");
                break;
        }

        html.Append("<p class=\"muted\">Back to the app after paying: ").Append(Encode(payment.ReturnUrl ?? "(none)"))
            .Append("; after cancelling: ").Append(Encode(payment.CancelUrl ?? "(none)"));
        if (language is { Length: > 0 })
        {
            html.Append(". Language asked for: ").Append(Encode(language));
        }

        html.Append(".</p><p class=\"muted\">The inspection API: <a href=\"").Append(NetsApi.Prefix).Append("/payments/").Append(Encode(Uri.EscapeDataString(payment.Id)))
            .Append("\">").Append(NetsApi.Prefix).Append("/payments/").Append(Encode(payment.Id)).Append("</a></p></body></html>");
        return html.ToString();
    }

    public static string Unknown(string id)
        => "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Unknown payment</title>" + Style + "</head><body>"
            + "<h1>Unknown payment</h1><p class=\"notice\">localtest's Nets has no payment <code>" + Encode(id) + "</code>. "
            + "Payments live in the front door's memory and are lost when it restarts; start the payment again from the service.</p></body></html>";

    private static void Button(StringBuilder html, string action, string id, string label, string language)
    {
        html.Append("<form method=\"post\" action=\"").Append(Encode(action)).Append("\">")
            .Append("<input type=\"hidden\" name=\"language\" value=\"").Append(Encode(language)).Append("\">")
            .Append("<button type=\"submit\" id=\"").Append(id).Append("\">").Append(Encode(label)).Append("</button></form>");
    }

    private static string? Payer(JsonObject? consumer)
    {
        if (consumer is null)
        {
            return null;
        }

        var name = consumer["company"]?["name"] is { } company ? Text(company)
            : string.Join(' ', new[] { Text(consumer["privatePerson"]?["firstName"]), Text(consumer["privatePerson"]?["lastName"]) }.Where(s => s is { Length: > 0 }));
        var email = Text(consumer["email"]);
        var text = string.Join(", ", new[] { name, email }.Where(s => s is { Length: > 0 }));
        return text.Length > 0 ? text : null;
    }

    private static long Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<long>(out var number) ? number : 0;

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
