using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Pricing;
using UniPos.Core.Receipts;

namespace UniPos.Tests;

/// <summary>Amounts of a store that types its prices in pounds, at 89,500 LBP to the dollar (one cent is 895 LBP).</summary>
public class LbpMoneyTests
{
    private const decimal Rate = 89_500m;
    private static readonly MoneyUnit Pounds = new(Rate);

    private static StoreSettings Store(PriceCurrency typed = PriceCurrency.Lbp, PriceCurrency shown = PriceCurrency.Lbp) =>
        new() { LbpEnabled = true, LbpRate = Rate, LbpRounding = 1_000, PriceCurrency = typed, DisplayCurrency = shown };

    [Theory]
    [InlineData(100_000)]
    [InlineData(1)]
    [InlineData(315_500)]
    [InlineData(12_345_678)]
    public void Whole_pounds_come_back_as_typed(int lbp)
    {
        var usd = Pounds.FromLbp(lbp);
        Assert.Equal(lbp, Pounds.ToLbp(usd));
        Assert.Equal(usd, Pounds.Round(usd));
        // Also after the rate changed and changed back.
        var other = new MoneyUnit(90_000m);
        Assert.Equal(lbp, other.ToLbp(other.Convert(usd, Pounds)));
        Assert.Equal(usd, Pounds.Convert(other.Convert(usd, Pounds), other));
    }

    [Theory]
    [InlineData(100_000, 3)]
    [InlineData(100_000, 7)]
    [InlineData(155_000, 250)]
    [InlineData(33_333, 99)]
    public void A_line_is_exactly_the_price_times_the_quantity(int price, int quantity)
    {
        var totals = CartCalculator.Calculate([new CartLineInput(Pounds.FromLbp(price), quantity)], DiscountType.None, 0, 0, true, unit: Pounds);
        Assert.Equal((decimal)price * quantity, Pounds.ToLbp(totals.Total));
    }

    [Fact]
    public void Discount_service_and_tax_add_up_in_pounds()
    {
        var random = new Random(7);
        for (var i = 0; i < 500; i++)
        {
            var lines = Enumerable.Range(0, random.Next(1, 8))
                .Select(_ => new CartLineInput(Pounds.FromLbp(random.Next(1, 400) * 500), random.Next(1, 6),
                    random.Next(3) == 0 ? DiscountType.Percent : DiscountType.None, random.Next(0, 30)))
                .ToList();
            var t = CartCalculator.Calculate(lines, DiscountType.Amount, Pounds.FromLbp(random.Next(0, 90_000)), 11m, i % 2 == 0, 10m, Pounds);

            decimal L(decimal usd) => Pounds.ToLbp(usd);
            Assert.Equal(L(t.Subtotal), t.Lines.Sum(l => L(l.Gross)));
            Assert.Equal(L(t.CartDiscount), t.Lines.Sum(l => L(l.CartDiscountShare)));
            var service = L(t.ServiceCharge) + (i % 2 == 0 ? 0 : L(t.ServiceChargeTax));
            Assert.Equal(L(t.Total), t.Lines.Sum(l => L(l.Total)) + service);
            Assert.Equal(L(t.TaxTotal), t.Lines.Sum(l => L(l.Tax)) + L(t.ServiceChargeTax));
        }
    }

    [Fact]
    public void Ten_percent_off_155_000_is_15_500()
    {
        var t = CartCalculator.Calculate([new CartLineInput(Pounds.FromLbp(155_000), 1)], DiscountType.Percent, 10m, 0, true, unit: Pounds);
        Assert.Equal((15_500m, 139_500m), (Pounds.ToLbp(t.CartDiscount), Pounds.ToLbp(t.Total)));
        Assert.Equal(140_000m, Lbp.ToPay(t.Total, Rate, 1_000)); // paid in notes
    }

    [Fact]
    public void The_pounds_or_the_cents_on_the_screen_pay_the_sale()
    {
        var due = Pounds.FromLbp(300_000); // $3.35195...
        var pounds = CashSettlement.Calculate(due, new CashTender(0, 300_000m), Rate, 1_000);
        Assert.Equal((true, 0m, 0m, due), (pounds.IsCovered, pounds.ChangeUsd, pounds.ChangeLbp, pounds.AppliedFromLbp));

        var cents = CashSettlement.Calculate(due, new CashTender(3.35m, 0), Rate, 1);
        Assert.Equal((true, 0m, 0m, due, 0m), (cents.IsCovered, cents.ChangeUsd, cents.ChangeLbp, cents.AppliedUsd, cents.AppliedFromLbp));

        var twenty = CashSettlement.Calculate(due, new CashTender(20m, 0, ChangeCurrency.Mixed), Rate, 1_000);
        Assert.Equal((16m, 58_000m), (twenty.ChangeUsd, twenty.ChangeLbp)); // 20 x 89,500 - 300,000 = 1,490,000

        var tooLittle = CashSettlement.Calculate(due, new CashTender(0, 299_000m), Rate, 1_000);
        Assert.Equal((false, 1_000m), (tooLittle.IsCovered, tooLittle.ShortLbp));
        Assert.False(CashSettlement.Calculate(due, new CashTender(3.34m, 0), Rate, 1_000).IsCovered);
    }

    [Theory]
    [InlineData(300_000, 7, 1_000, 43_000, 42_000)]
    [InlineData(100_500, 2, 1_000, 50_000, 50_500)]
    [InlineData(2_000, 3, 1_000, 667, 666)] // less than a note each
    public void A_bill_is_split_in_notes(int total, int people, int step, int first, int last)
    {
        var parts = OrderPricing.SplitEvenly(Pounds.FromLbp(total), people, Pounds, step).Select(Pounds.ToLbp).ToList();
        Assert.Equal((people, (decimal)total, (decimal)first, (decimal)last), (parts.Count, parts.Sum(), parts[0], parts[^1]));
    }

    [Fact]
    public void A_refund_is_shared_between_the_payments_to_the_pound()
    {
        var paid = new Dictionary<PaymentMethod, decimal>
        {
            [PaymentMethod.Card] = Pounds.FromLbp(200_000), [PaymentMethod.CashLbp] = Pounds.FromLbp(100_001),
        };
        var shares = RefundAllocator.Allocate(Pounds.FromLbp(100_000), paid, RefundDestination.OriginalPayment, Pounds);
        Assert.Equal(100_000m, shares.Sum(s => Pounds.ToLbp(s.Amount)));
        Assert.Equal([66_666m, 33_334m], shares.Select(s => Pounds.ToLbp(s.Amount)).Order().Reverse());
        Assert.Throws<BusinessRuleException>(() => RefundAllocator.Allocate(Pounds.FromLbp(300_002), paid, RefundDestination.OriginalPayment, Pounds));
    }

    [Theory]
    [InlineData("315000", 315_000)]
    [InlineData("315,000", 315_000)]
    [InlineData("315.000", 315_000)]
    [InlineData("1.250.000", 1_250_000)]
    [InlineData(" 1 250 000 ", 1_250_000)]
    [InlineData("٣١٥٠٠٠", 315_000)]
    public void Prices_in_pounds_are_read_as_people_type_them(string text, int lbp)
    {
        var typed = TypedMoney.For(Store());
        Assert.True(typed.TryParse(text, out var usd));
        Assert.Equal(lbp, Pounds.ToLbp(usd));
        Assert.Equal(lbp.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture), typed.Text(usd));
    }

    [Fact]
    public void Prices_in_dollars_are_read_as_before()
    {
        var typed = TypedMoney.For(Store(PriceCurrency.Usd));
        Assert.True(typed.TryParse("$4.5", out var usd));
        Assert.Equal((4.5m, "4.50", "$4.50"), (usd, typed.Text(usd), typed.Format(usd)));
        Assert.False(typed.TryParse("abc", out _));
        Assert.False(TypedMoney.For(Store()).TryParse("", out _));
    }

    [Fact]
    public void Amounts_are_shown_in_the_chosen_currency_with_the_other_one_for_the_total()
    {
        var usd = Pounds.FromLbp(139_500);
        var inLbp = SaleMoney.For(Store());
        Assert.Equal(("139,500 LBP", "140,000 LBP", "$1.56"), (inLbp.Format(usd), inLbp.Total(usd), inLbp.OtherTotal(usd)));
        var inUsd = SaleMoney.For(Store(shown: PriceCurrency.Usd));
        Assert.Equal(("$1.56", "$1.56", "140,000 LBP"), (inUsd.Format(usd), inUsd.Total(usd), inUsd.OtherTotal(usd)));

        // Without pounds, or for a sale made while they were off, dollars it is.
        var off = Store();
        off.LbpEnabled = false;
        Assert.Equal(("$1.56", null), (SaleMoney.For(off).Format(usd), SaleMoney.For(off).OtherTotal(usd)));
        Assert.False(SaleMoney.For(Store(), saleRate: 0).InLbp);
    }

    [Fact]
    public void A_receipt_in_pounds_keeps_dollars_handed_over_in_dollars()
    {
        var total = Pounds.FromLbp(300_000);
        var money = SaleMoney.For(Store());
        var text = ReceiptFormatter.FormatText(new ReceiptDocument
        {
            Title = "Receipt", StoreName = "Shop", Number = "R1", Date = DateTime.Today, Cashier = "Casey",
            Lines = [new ReceiptLine("Crepe", null, 3, Pounds.FromLbp(100_000), 0, total)],
            Subtotal = total, Total = total, Money = money, TotalText = money.Total(total), SecondaryTotal = money.OtherTotal(total),
            Payments = [new ReceiptPayment("Cash", 20m, Money.Format(20m, "$"))], Change = 16m, ChangeLbp = Lbp.Format(58_000m),
        });
        foreach (var expected in new[] { "3 x 100,000 LBP", "300,000 LBP", "$3.35", "$20.00", "$16.00", "58,000 LBP" }) Assert.Contains(expected, text);
        Assert.DoesNotContain("$1.12", text);
    }

    [Fact]
    public void A_store_without_pounds_types_and_shows_dollars_whatever_is_chosen()
    {
        var s = Store();
        s.LbpEnabled = false;
        Assert.Equal((MoneyUnit.Cents, false), (s.PriceUnit, s.ShowsLbp));
    }
}
