// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;

namespace Aftory.Shop;

/// <summary>Stands in for the operator's payment page in test mode. Asks for no card and no data.</summary>
internal static class TestPage
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/test-pay/{token}", (string token, OrderStore orders, ShopOptions options) =>
            Order.IsToken(token) && orders.Find(token) is { } order ? Results.Content(Html(order, options), "text/html; charset=utf-8") : Results.NotFound());

        app.MapPost("/test-pay/{token}", async (string token, OrderStore orders, TestOperator payments, Sales sales, ShopOptions options, CancellationToken ct) =>
        {
            if (!Order.IsToken(token) || orders.Find(token) is not { } order)
            {
                return Results.NotFound();
            }

            payments.Pay(order);
            await sales.CatchUpAsync(token, ct);
            await sales.TellAsync(token, ct);
            return Results.Redirect($"{options.BuyPage(order.Lang)}#order={token}");
        });
    }

    private static string Html(Order order, ShopOptions options)
    {
        var pl = order.Lang == "pl";
        var back = $"{options.BuyPage(order.Lang)}?plan={order.Installations}&period={(order.Yearly ? "year" : "month")}";
        var again = order.Payments.Count > 0;
        return $$"""
            <!doctype html>
            <html lang="{{order.Lang}}"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>{{(pl ? "Płatność próbna" : "Test payment")}}</title>
            <style>body{font:17px/1.5 system-ui,sans-serif;background:#0a1322;color:#eef3fb;display:grid;place-items:center;min-height:100vh;margin:0}main{max-width:420px;padding:32px}h1{font-size:30px;line-height:1.1;margin:0 0 16px}b{font-size:34px;display:block;margin:20px 0}button,a{font:600 16px system-ui;display:block;box-sizing:border-box;width:100%;text-align:center;padding:14px;border-radius:12px;border:0;margin-top:12px;cursor:pointer}button{background:#2968e8;color:#fff}a{color:#80b5ff;text-decoration:none}</style>
            <main><h1>{{(pl ? "Płatność próbna" : "Test payment")}}</h1>
            <p>{{(pl ? "Tu będzie strona operatora płatności. Teraz nic nie płacisz." : "The payment operator’s page will be here. You pay nothing now.")}}</p>
            <b>{{WebUtility.HtmlEncode(Mailer.Money(order.Total, pl))}}</b>
            <form method="post"><button>{{(again && !order.Yearly ? (pl ? "Opłać kolejny miesiąc" : "Pay the next month") : pl ? "Zapłać na próbę" : "Pay as a test")}}</button></form>
            <a href="{{WebUtility.HtmlEncode(back)}}">{{(pl ? "Wróć bez płacenia" : "Go back without paying")}}</a></main></html>
            """;
    }
}
