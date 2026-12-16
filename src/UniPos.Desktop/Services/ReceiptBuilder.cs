using UniPos.Core.Text;
using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Pricing;
using UniPos.Core.Receipts;
using UniPos.Data.Services;

namespace UniPos.Desktop.Services;

/// <summary>
/// Turns sales, returns and shift summaries into printable documents. Customer receipts use the receipt language
/// from Settings; internal reports (X/Z, purchase orders) use the language of the screen.
/// </summary>
public static class ReceiptBuilder
{
    public static ReceiptDocument FromSale(Sale sale, StoreSettings s, bool isCopy = false)
    {
        var lang = s.ReceiptLanguage;
        string R(string key, params object?[] args) => Loc.Format(lang, key, args);
        var money = SaleMoney.For(s, sale.ExchangeRate);

        var extra = new List<string>();
        if (sale.Status == SaleStatus.Voided)
            extra.Add(R("Receipt.Voided", sale.VoidedAt, sale.VoidReason));
        if (sale.Customer is not null)
        {
            if (sale.LoyaltyPointsEarned > 0) extra.Add(R("Receipt.PointsEarned", sale.LoyaltyPointsEarned));
            if (sale.LoyaltyPointsRedeemed > 0) extra.Add(R("Receipt.PointsRedeemed", sale.LoyaltyPointsRedeemed));
            extra.Add(R("Receipt.PointsBalance", sale.Customer.LoyaltyPoints));
            if (sale.Customer.StoreCredit > 0) extra.Add(R("Receipt.CreditBalance", money.Format(sale.Customer.StoreCredit, lang)));
        }
        if (sale.Channel != SalesChannel.InStore) extra.Add(R("Receipt.Channel", Loc.Get(lang, $"Enum.SalesChannel.{sale.Channel}")));
        if (!string.IsNullOrWhiteSpace(sale.Courier)) extra.Add(R("Receipt.Courier", sale.Courier));
        if (!string.IsNullOrWhiteSpace(sale.DeliveryReference)) extra.Add(R("Receipt.DeliveryRef", sale.DeliveryReference));
        if (s.PrintNoteOnReceipt && !string.IsNullOrWhiteSpace(sale.Notes)) extra.Add(R("Receipt.Note", sale.Notes));

        // Cash is printed as handed over (before change), in each currency.
        var payments = sale.Payments
            .Where(p => p.Method is not (PaymentMethod.Cash or PaymentMethod.CashLbp))
            .Select(p => new ReceiptPayment(PaymentLabel(lang, p.Method, p.Reference), p.Amount))
            .ToList();
        if (sale.TipTotal > 0)
        {
            payments.Add(new ReceiptPayment(R("Receipt.CardTip"), sale.TipTotal));
            payments.Add(new ReceiptPayment(R("Receipt.CardCharged"), sale.Payments.Where(p => p.Method == PaymentMethod.Card).Sum(p => p.Amount + p.Tip)));
        }
        if (sale.CashTendered > 0)
            payments.Add(new ReceiptPayment(PaymentLabel(lang, PaymentMethod.Cash, null), sale.CashTendered, Money.Format(sale.CashTendered, s.CurrencySymbol)));
        if (sale.CashTenderedLbp > 0)
            payments.Add(new ReceiptPayment(PaymentLabel(lang, PaymentMethod.CashLbp, null), 0, Lbp.Format(sale.CashTenderedLbp, lang)));

        if (sale.ExchangeRate > 0) extra.Insert(0, R("Receipt.Rate", sale.ExchangeRate.ToString("N0")));

        return new ReceiptDocument
        {
            Title = R("Receipt.SalesTitle"),
            OrderNumber = sale.OrderNumber,
            // At a table, like its bill: where, who served and how many.
            OrderName = sale.TableName is null ? null : sale.CallName,
            ServerName = sale.TableName is null ? null : sale.Server?.FullName,
            Guests = sale.Guests,
            Language = lang,
            StoreName = s.StoreName,
            StoreAddress = s.Address,
            StorePhone = s.Phone,
            TaxNumber = s.TaxNumber,
            Number = sale.ReceiptNumber,
            Date = sale.CreatedAt,
            Cashier = sale.User?.FullName ?? "",
            Customer = sale.Customer?.FullName,
            Lines = sale.Lines.Select(l => new ReceiptLine(
                l.ProductName, l.Options, l.Quantity, l.UnitPrice, l.DiscountAmount, l.UnitPrice * l.Quantity)
                { DealName = l.PriceRuleName, RegularPrice = l.RegularPrice }).ToList(),
            Subtotal = sale.Subtotal,
            Discount = sale.DiscountTotal,
            Tax = sale.TaxTotal,
            TaxRate = sale.TaxRate ?? s.TaxRate,
            PricesIncludeTax = sale.PricesIncludeTax ?? s.PricesIncludeTax,
            ServiceCharge = sale.ServiceCharge,
            ServiceChargePercent = sale.ServiceChargePercent,
            DeliveryFee = sale.DeliveryFee,
            Total = sale.Total,
            Money = money,
            TotalText = money.Total(sale.Total, lang),
            SecondaryTotal = money.OtherTotal(sale.Total, lang),
            Payments = payments,
            Change = sale.ChangeGiven,
            ChangeLbp = sale.ChangeGivenLbp > 0 ? Lbp.Format(sale.ChangeGivenLbp, lang) : null,
            ExtraLines = extra,
            Footer = s.ReceiptFooter,
            CurrencySymbol = s.CurrencySymbol,
            IsCopy = isCopy,
        };
    }

    /// <summary>The bill of an open order, before it is paid: what is on it and what it comes to now.</summary>
    /// <param name="totals">From <see cref="OrderPricing"/>, as the register shows them.</param>
    public static ReceiptDocument FromOrder(Order order, CartTotals totals, decimal serviceChargePercent, StoreSettings s, string cashier)
    {
        var lang = s.ReceiptLanguage;
        string R(string key, params object?[] args) => Loc.Format(lang, key, args);
        var money = SaleMoney.For(s);

        var extra = new List<string>();
        if (s.ActiveLbpRate > 0) extra.Add(R("Receipt.Rate", s.ActiveLbpRate.ToString("N0")));
        if (s.PrintNoteOnReceipt && !string.IsNullOrWhiteSpace(order.Notes)) extra.Add(R("Receipt.Note", order.Notes));

        return new ReceiptDocument
        {
            Title = R("Receipt.BillTitle"),
            Notice = R("Receipt.NotAReceipt"),
            OrderNumber = order.OrderNumber,
            OrderName = order.Label,
            ServerName = order.Server?.FullName,
            Guests = order.Guests,
            Language = lang,
            StoreName = s.StoreName,
            StoreAddress = s.Address,
            StorePhone = s.Phone,
            TaxNumber = s.TaxNumber,
            Number = "",
            Date = DateTime.Now,
            Cashier = order.Server is null ? cashier : "", // the server's name is what the guests know
            Customer = order.Customer?.FullName,
            Lines = order.Lines.Select((l, i) => new ReceiptLine(
                l.ProductName, l.Options, l.Quantity, l.UnitPrice, totals.Lines[i].Discount, l.UnitPrice * l.Quantity)
                // Not when another price was typed over it: that one is the cashier's.
                { DealName = l.PriceRuleName, RegularPrice = l.UnitPrice == l.MenuPrice ? l.RegularPrice : null }).ToList(),
            Subtotal = totals.Subtotal,
            Discount = totals.DiscountTotal,
            ServiceCharge = totals.ServiceCharge,
            ServiceChargePercent = serviceChargePercent,
            Tax = totals.TaxTotal,
            TaxRate = s.TaxRate,
            PricesIncludeTax = s.PricesIncludeTax,
            Total = totals.Total,
            Money = money,
            TotalText = money.Total(totals.Total, lang),
            SecondaryTotal = money.OtherTotal(totals.Total, lang),
            ExtraLines = extra,
            Footer = s.ReceiptFooter,
            CurrencySymbol = s.CurrencySymbol,
        };
    }

    public static ReceiptDocument FromReturn(SaleReturn ret, Sale sale, StoreSettings s, string cashier)
    {
        var lang = s.ReceiptLanguage;
        string R(string key, params object?[] args) => Loc.Format(lang, key, args);

        var lines = ret.Lines.Select(rl =>
        {
            var sl = sale.Lines.First(l => l.Id == rl.SaleLineId);
            return new ReceiptLine(sl.ProductName, (sl.Options + (rl.Restocked ? "" : R("Receipt.NotRestocked"))).Trim(),
                rl.Quantity, sale.PriceUnit.Round(rl.RefundAmount / rl.Quantity), 0, rl.RefundAmount);
        }).ToList();

        var extra = new List<string>();
        if (!string.IsNullOrWhiteSpace(ret.Reason)) extra.Add(R("Receipt.Reason", ret.Reason));
        if (ret.LoyaltyPointsRestored > 0) extra.Add(R("Receipt.PointsBack", ret.LoyaltyPointsRestored));
        if (ret.LoyaltyPointsRemoved > 0) extra.Add(R("Receipt.PointsTaken", ret.LoyaltyPointsRemoved));

        return new ReceiptDocument
        {
            Title = R("Receipt.ReturnTitle"),
            Language = lang,
            StoreName = s.StoreName,
            StoreAddress = s.Address,
            StorePhone = s.Phone,
            TaxNumber = s.TaxNumber,
            Number = ret.ReturnNumber,
            Reference = R("Receipt.OriginalReceipt", sale.ReceiptNumber),
            Date = ret.CreatedAt,
            Cashier = cashier,
            Customer = sale.Customer?.FullName,
            Lines = lines,
            Subtotal = ret.TotalRefund - ret.ServiceChargeRefund,
            ServiceCharge = ret.ServiceChargeRefund,
            ServiceChargePercent = sale.ServiceChargePercent,
            Tax = ret.TaxRefund,
            TaxRate = s.TaxRate,
            PricesIncludeTax = true, // refunds always include the tax that was charged
            Total = ret.TotalRefund,
            // What the customer paid, at the rate it was paid at.
            Money = SaleMoney.For(s, sale.ExchangeRate),
            TotalLabel = R("Receipt.Refund"),
            Payments = ret.Refunds
                .GroupBy(r => r.Method)
                .OrderBy(g => g.Key)
                .Select(g => new ReceiptPayment(
                    R("Receipt.RefundedTo", Loc.Get(lang, $"Enum.RefundMethod.{g.Key}")),
                    g.Sum(r => r.Amount),
                    g.Key switch
                    {
                        RefundMethod.CashLbp => Lbp.Format(g.Sum(r => r.AmountLbp), lang),
                        RefundMethod.Cash => Money.Format(g.Sum(r => r.Amount), s.CurrencySymbol),
                        _ => null,
                    }))
                .ToList(),
            ExtraLines = extra,
            CurrencySymbol = s.CurrencySymbol,
        };
    }

    public static IReadOnlyList<string> ShiftReport(ShiftSummary sum, StoreSettings s)
    {
        const int w = 42;
        string M(decimal v) => Money.Format(v, s.CurrencySymbol);
        string Row(string l, string r)
        {
            if (r.Length > w - 2) r = r[..(w - 2)]; // a very long name must not break the report
            return l.PadRight(w - r.Length - 1)[..(w - r.Length - 1)] + " " + r;
        }
        var rule = new string('-', w);

        var lines = new List<string>
        {
            s.StoreName.ToUpperInvariant(),
            Loc.T(sum.ClosedAt is null ? "Report.XTitle" : "Report.ZTitle"),
            rule,
            Row(Loc.T("Report.Shift"), sum.ShiftId.ToString()),
            Row(Loc.T("Common.Cashier"), sum.Cashier),
            Row(Loc.T("Report.Opened"), DateText.DateTime(sum.OpenedAt)),
            Row(Loc.T("Report.Closed"), (sum.ClosedAt is { } closed ? DateText.DateTime(closed) : "-")),
        };
        if (!string.IsNullOrWhiteSpace(sum.Till)) lines.Insert(lines.Count - 2, Row(Loc.T("Report.Till"), sum.Till));
        foreach (var h in sum.Handovers)
            lines.Add(Row("  " + Loc.T("Report.HandedOver", h.To), DateText.Time(h.At)));
        if (sum.ClosedBy is not null) lines.Add(Row(Loc.T("Report.ClosedBy"), sum.ClosedBy));
        lines.AddRange(
        [
            rule,
            Row(Loc.T("Reports.Transactions"), sum.SalesCount.ToString()),
            Row(Loc.T("Report.Voided"), sum.VoidedCount.ToString()),
            Row(Loc.T("Reports.ItemsSold"), sum.ItemsSold.ToString()),
            Row(Loc.T("Reports.GrossSales"), M(sum.GrossSales)),
            Row(Loc.T("Common.Discounts"), M(-sum.Discounts)),
            Row(Loc.T("Common.Tax"), M(sum.Tax)),
        ]);
        if (sum.ServiceCharges != 0) lines.Add(Row(Loc.T("Report.ServiceCharges"), M(sum.ServiceCharges)));
        lines.AddRange(
        [
            Row(Loc.T("Reports.TotalSales"), M(sum.TotalSales)),
            rule,
            Loc.T("Common.Payments"),
        ]);
        foreach (var method in Enum.GetValues<PaymentMethod>())
            if (sum.Payments.TryGetValue(method, out var amount))
                lines.Add(Row("  " + Loc.EnumText(method), M(amount)));
        if (sum.CardTips > 0)
        {
            lines.Add(Row("  " + Loc.T("Report.CardTips"), M(sum.CardTips)));
            if (sum.TipsByServer.Count > 1 || sum.TipsByServer.Any(t => t.Name != sum.Cashier))
                foreach (var tip in sum.TipsByServer) lines.Add(Row("    " + tip.Name, M(tip.Amount)));
            if (sum.ClosedAt is not null && sum.TipsOwed > 0) lines.Add(Row("  " + Loc.T("Report.TipsOwed"), M(sum.TipsOwed)));
        }
        if (sum.OpenOrders > 0) lines.Add(Row(Loc.T("Report.OpenOrders"), sum.OpenOrders.ToString()));
        foreach (var order in sum.OpenOrderList) lines.Add(Row("  " + order.Name, M(order.Amount)));

        lines.Add(rule);
        lines.Add(Loc.T("Report.Returns", sum.ReturnsCount));
        foreach (var method in Enum.GetValues<RefundMethod>())
            if (sum.Refunds.TryGetValue(method, out var amount))
                lines.Add(Row("  " + Loc.EnumText(method), M(-amount)));

        lines.Add(rule);
        lines.Add(Loc.T("Report.CashDrawer"));
        lines.Add(Row("  " + Loc.T("Shift.OpeningFloat"), M(sum.OpeningFloat)));
        lines.Add(Row("  " + Loc.T("Shift.CashSales"), M(sum.CashSales)));
        if (sum.DeliveryCash != 0) lines.Add(Row("  " + Loc.T("Shift.DeliveryCash"), M(sum.DeliveryCash)));
        lines.Add(Row("  " + Loc.T("Shift.PayIns"), M(sum.PayIns)));
        lines.Add(Row("  " + Loc.T("Shift.PayOuts"), M(-sum.PayOuts)));
        lines.Add(Row("  " + Loc.T("Shift.CashRefunds"), M(-sum.CashRefunds)));
        lines.Add(Row("  " + Loc.T("Shift.Expected"), M(sum.ExpectedCash)));
        if (sum.NoSaleOpenings > 0) lines.Add(Row("  " + Loc.T("Report.NoSaleOpenings"), sum.NoSaleOpenings.ToString()));
        if (sum.CountedCash is { } counted)
        {
            lines.Add(Row("  " + Loc.T("Report.Counted"), M(counted)));
            lines.Add(Row("  " + Loc.T("Report.OverShort"), M(sum.Variance ?? 0)));
        }

        if (sum.ShowLbp)
        {
            string L(decimal v) => Lbp.Format(v);
            lines.Add(rule);
            lines.Add(Loc.T("Report.CashDrawerLbp"));
            lines.Add(Row("  " + Loc.T("Shift.OpeningFloat"), L(sum.OpeningFloatLbp)));
            lines.Add(Row("  " + Loc.T("Shift.CashSales"), L(sum.CashSalesLbp)));
            if (sum.DeliveryCashLbp != 0) lines.Add(Row("  " + Loc.T("Shift.DeliveryCash"), L(sum.DeliveryCashLbp)));
            lines.Add(Row("  " + Loc.T("Shift.PayIns"), L(sum.PayInsLbp)));
            lines.Add(Row("  " + Loc.T("Shift.PayOuts"), L(-sum.PayOutsLbp)));
            lines.Add(Row("  " + Loc.T("Shift.CashRefunds"), L(-sum.CashRefundsLbp)));
            lines.Add(Row("  " + Loc.T("Shift.Expected"), L(sum.ExpectedCashLbp)));
            if (sum.CountedCashLbp is { } countedLbp)
            {
                lines.Add(Row("  " + Loc.T("Report.Counted"), L(countedLbp)));
                lines.Add(Row("  " + Loc.T("Report.OverShort"), L(sum.VarianceLbp ?? 0)));
            }
        }

        if (sum.CashMovements.Count > 0)
        {
            lines.Add(rule);
            lines.Add(Loc.T("Report.CashMovements"));
            foreach (var m in sum.CashMovements)
            {
                var signed = m.Type == CashMovementType.PayIn ? m.Amount : -m.Amount;
                lines.Add(Row($"  {DateText.Time(m.CreatedAt)} {m.Reason}", m.Currency == CashCurrency.Lbp ? Lbp.Format(signed) : M(signed)));
            }
        }

        lines.Add(rule);
        lines.Add(Loc.T("Report.Printed", DateTime.Now));
        return lines;
    }

    public static IReadOnlyList<string> PurchaseOrder(PurchaseOrder po, StoreSettings s)
    {
        string M(decimal v) => Money.Format(v, s.CurrencySymbol);
        var lines = new List<string>
        {
            s.StoreName.ToUpperInvariant(),
            s.Address ?? "",
            "",
            Loc.T("Report.PurchaseOrder", po.OrderNumber),
            Loc.T("Report.Supplier", po.Supplier?.Name),
            Loc.T("Report.Date", po.CreatedAt),
            po.ExpectedDate is { } d ? Loc.T("Report.Expected", d) : "",
            Loc.T("Report.Status", Loc.EnumText(po.Status)),
            new string('-', 78),
            Loc.T("Report.PoHeader"),
            new string('-', 78),
        };
        foreach (var l in po.Lines)
        {
            var name = l.ItemName;
            if (name.Length > 30) name = name[..30];
            var sku = l.ItemDetail;
            if (sku.Length > 20) sku = sku[..20];
            lines.Add($"{sku,-20} {name,-30} {l.QuantityOrdered,5} {M(l.UnitCost),9} {M(l.LineTotal),10}");
        }
        lines.Add(new string('-', 78));
        lines.Add($"{Loc.T("Report.Total"),-57} {po.TotalUnits,5} {"",9} {M(po.Total),10}".TrimEnd());
        if (!string.IsNullOrWhiteSpace(po.Notes)) { lines.Add(""); lines.Add(Loc.T("Report.Notes", po.Notes)); }
        return lines;
    }

    private static string PaymentLabel(string language, PaymentMethod method, string? reference) =>
        Loc.Get(language, $"Enum.PaymentMethod.{method}") + (string.IsNullOrWhiteSpace(reference) ? "" : $" ({reference})");
}
