using System.Text.Json;
using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Pricing;
using UniPos.Core.Security;
using UniPos.Core.Text;
using Microsoft.EntityFrameworkCore;
using UniPos.Core.Localization;

namespace UniPos.Data.Services;

public class SalesService(IDbContextFactory<PosDbContext> factory)
{
    /// <summary>Most sales the history screen lists at once (newest first).</summary>
    public const int HistoryLimit = 1000;

    public Task<Sale> CompleteSaleAsync(CheckoutRequest request, CancellationToken ct = default) =>
        QueryHelpers.RetryOnTillConflictAsync(() => CompleteOnceAsync(request, ct), ct);

    private async Task<Sale> CompleteOnceAsync(CheckoutRequest request, CancellationToken ct)
    {
        if (request.Lines.Count == 0 && request.OrderId is null) throw new BusinessRuleException(Loc.T("Err.CartEmpty"));
        if (request.DeliveryFee < 0) throw new BusinessRuleException(Loc.T("Err.DeliveryFeeNegative"));
        if (request.DeliveryFee > 0 && request.Channel == SalesChannel.InStore)
            throw new BusinessRuleException(Loc.T("Err.DeliveryFeeInStore"));
        if (request.Channel != SalesChannel.InStore && request.OrderId is not null)
            throw new BusinessRuleException(Loc.T("Err.OnlineNotKeptOpen"));
        if (request.Channel != SalesChannel.InStore && request.CustomerId is null)
            throw new BusinessRuleException(Loc.T("Err.OnlineNeedsCustomer"));
        var parts = request.Parts ?? [new PaymentPart(0, request.Payments)
        {
            ChangeIn = request.ChangeIn, GiveChangeUsd = request.GiveChangeUsd, GiveChangeLbp = request.GiveChangeLbp,
        }];
        if (request.Channel == SalesChannel.InStore && parts.Any(x => x.Payments.Any(p => p.Method == PaymentMethod.Delivery && p.Amount > 0)))
            throw new BusinessRuleException(Loc.T("Err.DeliveryPaymentInStore"));

        await using var db = await factory.CreateDbContextAsync(ct);
        var settings = await db.Settings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync(ct) ?? new StoreSettings();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == request.UserId && u.IsActive, ct)
                   ?? throw new BusinessRuleException(Loc.T("Err.CashierInactive"));
        if (!Permissions.Has(user.Role, Permission.TakePayments)) throw new BusinessRuleException(Loc.T("Err.WaitersCantPay"));
        var features = await FeatureService.ReadAsync(db, request.TillId, ct);
        if (request.Channel != SalesChannel.InStore && !features.Delivery)
            throw new BusinessRuleException(Loc.T("Err.DeliveryOff"));
        if (!features.Tips && parts.Any(x => x.Payments.Any(p => p.Tip > 0)))
            throw new BusinessRuleException(Loc.T("Err.TipsOff"));

        Shift? shift = null;
        if (request.ShiftId is { } shiftId)
        {
            shift = await db.Shifts.FirstOrDefaultAsync(s => s.Id == shiftId, ct);
            if (shift is null || shift.Status != ShiftStatus.Open)
                throw new BusinessRuleException(Loc.T("Err.ShiftClosedSell"));
            // Saved with the sale, so a drawer closed meanwhile (its Z report already counted) refuses this sale.
            db.Entry(shift).Property(s => s.Status).IsModified = true;
        }

        // Paying an open order: what was ordered, at the prices it was ordered at. Otherwise the cart, at today's menu.
        var order = request.OrderId is { } orderId
            ? await OrderService.LoadOpenAsync(db, orderId, request.OrderVersion, ct)
            : null;
        // An online order is delivered; otherwise eat in, unless takeaway was asked where the till offers it.
        var orderType = order is not null ? order.OrderType
            : request.Channel != SalesChannel.InStore ? OrderType.Delivery
            : request.OrderType == OrderType.Takeaway && features.Takeaway ? OrderType.Takeaway
            : OrderType.EatIn;
        var priced = order is not null
            ? order.Lines.Select(PricedLine.FromOrder).ToList()
            : await Checkout.PriceAsync(db, request.Lines, features, settings, orderType, Checkout.PricingTime(request.PricedAt, DateTime.Now), ct);
        // An order was checked as it was sent.
        var ageChecked = order is null && Checkout.CheckAge(features, settings, priced, request.AgeChecked);
        if (order?.Lines.FirstOrDefault(l => l.IsHeld) is { } held) throw new BusinessRuleException(Loc.T("Err.ItemsOnHold", held.ProductName));
        if (priced.Count == 0) throw new BusinessRuleException(Loc.T("Err.CartEmpty"));

        Customer? customer = null;
        if ((order is not null ? order.CustomerId : request.CustomerId) is { } customerId)
            customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, ct)
                       ?? throw new BusinessRuleException(Loc.T("Err.CustomerNotFound"));

        var serviceRemovedBy = order?.ServiceChargeRemovedByUserId;
        if (order is null && request.RemoveServiceCharge
            && OrderPricing.ServiceChargePercent(settings, features, request.Channel, orderType, removed: false) > 0)
            serviceRemovedBy = await Checkout.ApproverAsync(db, user, request.ServiceChargeApprovedByUserId, Permission.RemoveServiceCharge, ct)
                               ?? throw new BusinessRuleException(Loc.T("Err.ServiceChargeNeedsApproval"));
        var servicePercent = OrderPricing.ServiceChargePercent(settings, features, request.Channel, orderType, serviceRemovedBy is not null);

        var (discountType, discountValue) = order is not null
            ? (order.CartDiscountType, order.CartDiscountValue)
            : (request.CartDiscountType, request.CartDiscountValue);
        var unit = settings.PriceUnit;
        var totals = CartCalculator.Calculate(
            priced.Select(l => l.ToInput()).ToList(), discountType, discountValue, settings.TaxRate, settings.PricesIncludeTax, servicePercent, unit);
        await Checkout.EnforcePriceRulesAsync(db, user, request.ApprovedByUserId, totals, priced, settings, order?.ApprovedReductionPercent ?? 0, ct);

        // Payments.
        var sale = new Sale
        {
            CreatedAt = DateTime.Now,
            UserId = user.Id,
            CustomerId = customer?.Id,
            ShiftId = shift?.Id,
            TaxRate = settings.TaxRate,
            PricesIncludeTax = settings.PricesIncludeTax,
            Subtotal = totals.Subtotal,
            DiscountTotal = totals.DiscountTotal,
            ServiceChargePercent = servicePercent,
            ServiceCharge = totals.ServiceCharge,
            ServiceChargeTax = totals.ServiceChargeTax,
            ServiceChargeRemovedByUserId = serviceRemovedBy,
            TaxTotal = totals.TaxTotal,
            Total = unit.Round(totals.Total + request.DeliveryFee),
            DeliveryFee = unit.Round(request.DeliveryFee),
            PriceCurrency = unit.IsLbp ? PriceCurrency.Lbp : PriceCurrency.Usd,
            Channel = request.Channel,
            Courier = request.Channel == SalesChannel.InStore ? null : QueryHelpers.Clean(request.Courier),
            DeliveryReference = request.Channel == SalesChannel.InStore ? null : QueryHelpers.Clean(request.DeliveryReference)?.ToUpperInvariant(),
            CartDiscountType = discountType,
            CartDiscountValue = discountType == DiscountType.None ? 0 : discountValue,
            Notes = order is not null ? order.Notes : QueryHelpers.Clean(request.Notes),
            Status = SaleStatus.Completed,
            OrderType = orderType,
            CallName = order is not null ? order.Label : QueryHelpers.Clean(request.CallName),
            TableName = order?.Table?.Name,
            Guests = order?.Guests,
            ServerId = order?.ServerId ?? user.Id,
            AgeCheckedByUserId = ageChecked ? user.Id : order?.AgeCheckedByUserId,
            AgeCheckedAt = ageChecked ? DateTime.Now : order?.AgeCheckedAt,
        };
        if (sale.CallName?.Length > 60) throw new BusinessRuleException(Loc.T("Err.CallNameLength"));
        // In pounds the same dollars are another amount at another rate: never charged at one the till didn't show.
        if (unit.IsLbp && request.ExchangeRate > 0) EnsureRate(settings, request.ExchangeRate);
        if (request.ExpectedTotal is { } shown && shown != sale.Total)
            throw new BusinessRuleException(Loc.T("Err.TotalChanged", SaleMoney.For(settings).Total(shown), SaleMoney.For(settings).Total(sale.Total)));
        if (request.Parts is null) parts = [parts[0] with { Amount = sale.Total }];
        ApplyPayments(sale, parts, customer, settings, request.ExchangeRate);

        // Lines + stock.
        sale.ReceiptNumber = await NextReceiptNumberAsync(db, settings.ReceiptPrefix, sale.CreatedAt, ct);
        if (order is not null)
        {
            (sale.OrderDay, sale.OrderNumber) = (order.OrderDay, order.OrderNumber);
        }
        else if (features.OrderNumbers)
        {
            sale.OrderDay = sale.CreatedAt.Date;
            sale.OrderNumber = await Checkout.TakeOrderNumberAsync(db, sale.CreatedAt.Date, ct);
        }
        for (var i = 0; i < priced.Count; i++)
        {
            var l = priced[i];
            var r = totals.Lines[i];
            sale.Lines.Add(new SaleLine
            {
                ProductId = l.Product.Id,
                ProductName = l.Name,
                Options = l.OptionsText,
                Sku = l.Product.Sku,
                CategoryName = l.Product.Category?.Name,
                UnitPrice = l.Charged,
                ListPrice = l.Charged != l.MenuPrice ? l.MenuPrice : null,
                // A price typed over the happy hour's is the cashier's, not the happy hour's.
                RegularPrice = l.Charged == l.MenuPrice ? l.RegularPrice : null,
                PriceRuleName = l.Charged == l.MenuPrice ? l.RuleName : null,
                UnitCost = l.Cost,
                Quantity = l.Quantity,
                Note = l.Note,
                DiscountAmount = r.Discount,
                TaxAmount = r.Tax,
                LineTotal = r.Total,
                Modifiers = l.Options.Select(o => new SaleLineModifier
                {
                    ModifierId = o.ModifierId, GroupName = o.GroupName, Name = o.Name, Price = o.Price, Cost = o.Cost, PartNumber = o.Part,
                }).ToList(),
                Parts = l.Parts.Select(p => p.CopyTo(new SaleLinePart())).ToList(),
            });
            // What an open order is paying for was already served: a count that has run out since can't stop the payment.
            foreach (var product in l.Contents)
                StockLedger.Apply(db, product, -l.Quantity, StockMovementType.Sale, user.Id, sale.ReceiptNumber,
                    allowNegative: settings.AllowNegativeStock || order is not null);
        }
        if (features.Recipes) await IngredientLedger.TakeForSaleAsync(db, priced, sale.ReceiptNumber, user.Id, ct);

        if (order is not null)
        {
            // Its tickets went to the kitchen as it was ordered; from now on they belong to the receipt.
            foreach (var ticket in await db.KitchenTickets.Where(t => t.OrderId == order.Id).ToListAsync(ct)) ticket.Sale = sale;
            order.Status = OrderStatus.Paid;
            order.ClosedAt = order.ChangedAt = sale.CreatedAt;
            order.ClosedByUserId = user.Id;
            order.Sale = sale;
        }
        else if (features.KitchenTickets)
        {
            Checkout.AddTickets(db, priced.SelectMany(Checkout.TicketLines), () => new KitchenTicket
            {
                Sale = sale, CreatedAt = sale.CreatedAt, OrderNumber = sale.OrderNumber, OrderType = sale.OrderType, CallName = sale.CallName,
            });
        }

        db.Sales.Add(sale);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new TillConflictException(Loc.T("Err.ConcurrentSale"));
        }
        catch (DbUpdateException ex) when (QueryHelpers.IsUniqueViolation(ex))
        {
            // The same receipt or order number taken by another till a moment earlier: tried again with the next.
            throw new TillConflictException(Loc.T("Err.ReceiptNumberTaken"));
        }
        return (await GetAsync(sale.Id, ct))!;
    }

    /// <summary>
    /// Takes the payments of each part (one for a normal sale, one per person when a bill is split evenly). Cash, change
    /// and the rest are worked out per part, as each person pays and gets their own change, and recorded together on the sale.
    /// </summary>
    internal static void ApplyPayments(
        Sale sale, IReadOnlyList<PaymentPart> parts, Customer? customer, StoreSettings settings, decimal shownRate)
    {
        var unit = settings.PriceUnit;
        if (unit.Round(parts.Sum(p => p.Amount) - sale.Total) != 0 || parts.Count > 1 && parts.Any(p => p.Amount <= 0))
            throw new BusinessRuleException(Loc.T("Err.PartsDontAddUp"));

        sale.ExchangeRate = settings.ActiveLbpRate;
        decimal pointsValue = 0, appliedUsd = 0, appliedFromLbp = 0;
        foreach (var part in parts)
        {
            var (points, cash, tender) = ApplyPart(sale, part, customer, settings, shownRate);
            pointsValue += points;
            appliedUsd += cash.AppliedUsd;
            appliedFromLbp += cash.AppliedFromLbp;
            sale.CashTendered += tender.Usd;
            sale.ChangeGiven += cash.ChangeUsd;
            sale.CashTenderedLbp += tender.Lbp;
            sale.ChangeGivenLbp += cash.ChangeLbp;
        }

        // Points are worked out once over all points payments: rounding each one up separately could need more
        // points than the customer has (two payments of $0.01 at 3 cents a point would take 2 points, not 1).
        if (pointsValue > 0 && customer is not null)
        {
            var points = (int)Math.Ceiling((unit.IsLbp ? Money.Round(pointsValue) : pointsValue) / settings.LoyaltyPointValue);
            if (customer.LoyaltyPoints < points)
                throw new BusinessRuleException(Loc.T("Err.CustomerPointsOnly", customer.LoyaltyPoints));
            customer.LoyaltyPoints -= points;
            sale.LoyaltyPointsRedeemed += points;
        }

        if (appliedUsd > 0)
            sale.Payments.Add(new Payment { Method = PaymentMethod.Cash, Amount = appliedUsd });
        if (appliedFromLbp > 0)
            sale.Payments.Add(new Payment { Method = PaymentMethod.CashLbp, Amount = appliedFromLbp });

        if (customer is not null)
        {
            var earningSpend = sale.Payments
                .Where(p => EarnsPoints(p.Method))
                .Sum(p => p.Amount);
            sale.LoyaltyPointsEarned = (int)Math.Floor(earningSpend * settings.LoyaltyPointsPerUnit);
            customer.LoyaltyPoints += sale.LoyaltyPointsEarned;
        }
    }

    /// <summary>Checks one part and adds its card, wallet, credit and points payments; returns the points' value and its cash.</summary>
    private static (decimal PointsValue, CashSettlement Cash, CashTender Tender) ApplyPart(
        Sale sale, PaymentPart part, Customer? customer, StoreSettings settings, decimal shownRate)
    {
        var payments = part.Payments;
        var unit = settings.PriceUnit;
        // One side of the cashier's split of the change is fixed, the other worked out.
        var giveLbp = part.GiveChangeUsd is null ? part.GiveChangeLbp : null;
        if (payments.Any(p => p.Amount < 0 || p.Tip < 0)) throw new BusinessRuleException(Loc.T("Err.PaymentNegative"));
        if (payments.Any(p => p.Tip > 0 && (p.Method != PaymentMethod.Card || p.Amount <= 0)))
            throw new BusinessRuleException(Loc.T("Err.TipNeedsCard"));

        var nonCash = payments.Where(p => !IsCash(p.Method) && p.Amount > 0).ToList();
        var nonCashTotal = nonCash.Sum(p => unit.Round(p.Amount));
        if (unit.Round(nonCashTotal - part.Amount) > 0)
            throw new BusinessRuleException(Loc.T("Err.NonCashExceeds"));

        var tender = new CashTender(
            Money.Round(payments.Where(p => p.Method == PaymentMethod.Cash).Sum(p => p.Amount)),
            Math.Round(payments.Where(p => p.Method == PaymentMethod.CashLbp).Sum(p => p.Amount), 0, MidpointRounding.AwayFromZero),
            part.ChangeIn, part.GiveChangeUsd, giveLbp);
        if (tender.Lbp > 0 || tender.ChangeIn != ChangeCurrency.Usd || tender.HasSplit) EnsureRate(settings, shownRate);

        var cashDue = unit.Round(part.Amount - nonCashTotal);
        // Cash handed over when other payments already cover the sale would all be "change": refuse it rather than
        // record cash in and out of the drawer that never happened.
        if (cashDue <= 0 && (tender.Usd > 0 || tender.Lbp > 0))
            throw new BusinessRuleException(Loc.T("Err.CashNotNeeded"));
        var cash = CashSettlement.Calculate(cashDue, tender, settings.ActiveLbpRate, settings.LbpRounding);
        if (!cash.IsCovered)
            throw new BusinessRuleException(Loc.T("Err.PaymentShort", cash.ShortUsd));
        // Pounds handed back (also the cents of dollar change) must be at the rate the cashier was shown.
        if (cash.ChangeLbp > 0) EnsureRate(settings, shownRate);

        foreach (var p in nonCash)
        {
            var amount = unit.Round(p.Amount);
            switch (p.Method)
            {
                case PaymentMethod.StoreCredit:
                    if (customer is null) throw new BusinessRuleException(Loc.T("Err.CreditNeedsCustomer"));
                    if (!unit.Covers(customer.StoreCredit, amount))
                        throw new BusinessRuleException(Loc.T("Err.CustomerCreditOnly", customer.StoreCredit));
                    customer.StoreCredit = Math.Max(0, customer.StoreCredit - amount);
                    // Less than half a cent left is only what pounds didn't divide into: not credit to show or use.
                    if (unit.IsLbp && Money.Round(customer.StoreCredit) == 0) customer.StoreCredit = 0;
                    break;

                case PaymentMethod.LoyaltyPoints:
                    if (customer is null) throw new BusinessRuleException(Loc.T("Err.PointsNeedCustomer"));
                    if (settings.LoyaltyPointValue <= 0) throw new BusinessRuleException(Loc.T("Err.LoyaltyDisabled"));
                    break;
            }
            sale.Payments.Add(new Payment { Method = p.Method, Amount = amount, Tip = unit.Round(p.Tip), Reference = QueryHelpers.Clean(p.Reference) });
        }
        return (nonCash.Where(p => p.Method == PaymentMethod.LoyaltyPoints).Sum(p => unit.Round(p.Amount)), cash, tender);
    }

    internal static bool IsCash(PaymentMethod method) => method is PaymentMethod.Cash or PaymentMethod.CashLbp;

    /// <summary>Money that earns (and, when refunded, takes back) loyalty points.</summary>
    internal static bool EarnsPoints(PaymentMethod method) =>
        method is PaymentMethod.Cash or PaymentMethod.CashLbp or PaymentMethod.Card or PaymentMethod.MobileWallet or PaymentMethod.Delivery;

    /// <summary>Refuses pounds when LBP is off, or when the rate changed after the till showed it to the customer.</summary>
    internal static void EnsureRate(StoreSettings settings, decimal shownRate)
    {
        if (settings.ActiveLbpRate <= 0) throw new BusinessRuleException(Loc.T("Err.LbpDisabled"));
        if (shownRate != settings.LbpRate)
            throw new BusinessRuleException(Loc.T("Err.RateChanged", settings.LbpRate.ToString("N0")));
    }

    internal static async Task<string> NextReceiptNumberAsync(PosDbContext db, string prefix, DateTime date, CancellationToken ct)
    {
        var stem = QueryHelpers.DayStem(prefix, date);
        var last = await QueryHelpers.Highest(db.Sales.Where(s => s.ReceiptNumber.StartsWith(stem)).Select(s => s.ReceiptNumber))
            .FirstOrDefaultAsync(ct);
        // A deleted sale's number is never given again: its paper receipt may still be out there.
        var deleted = await db.AppState.AsNoTracking().Where(s => s.Key == DeletedReceiptKey + stem).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return QueryHelpers.NextNumber(prefix, date, QueryHelpers.Later(last, deleted));
    }

    /// <summary>AppState key (plus the day's stem, "R20261026-") holding the highest receipt number deleted that day.</summary>
    internal const string DeletedReceiptKey = "DeletedReceipt:";

    public async Task<Sale?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await SaleQuery(db).FirstOrDefaultAsync(s => s.Id == id, ct);
    }

    public async Task<Sale?> GetByReceiptAsync(string receiptNumber, CancellationToken ct = default)
    {
        var number = receiptNumber.Trim().ToUpperInvariant();
        await using var db = await factory.CreateDbContextAsync(ct);
        return await SaleQuery(db).FirstOrDefaultAsync(s => s.ReceiptNumber == number, ct);
    }

    /// <summary>
    /// Sales for the history list, newest first: with cashier, customer, payments, item count and amount returned, but
    /// not their lines (thousands of rows nobody looks at); <see cref="GetLinesAsync"/> loads them for the sale opened.
    /// </summary>
    /// <param name="online">null = all sales, true = online orders only, false = in-store only.</param>
    public async Task<List<Sale>> SearchAsync(
        DateTime from, DateTime to, string? text = null, bool includeVoided = true, bool? online = null,
        SaleListFilter filter = SaleListFilter.All, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = Filtered(db, from, to, text, online)
            .Include(s => s.User)
            .Include(s => s.Server)
            .Include(s => s.AgeCheckedBy)
            .Include(s => s.Customer)
            .Include(s => s.Payments)
            .AsSplitQuery();

        if (!includeVoided && filter == SaleListFilter.All) filter = SaleListFilter.Completed;
        query = filter switch
        {
            SaleListFilter.Completed => query.Where(s => s.Status == SaleStatus.Completed),
            SaleListFilter.WithReturns => query.Where(s => s.Status == SaleStatus.Completed && db.Returns.Any(r => r.SaleId == s.Id)),
            SaleListFilter.Voided => query.Where(s => s.Status == SaleStatus.Voided),
            _ => query,
        };

        var list = await query.OrderByDescending(s => s.CreatedAt).Take(HistoryLimit).ToListAsync(ct);

        // What came back on each listed sale, so the list can show it and what the sale is worth after it.
        var ids = list.Select(s => s.Id).ToList();
        var refunded = await db.Returns.AsNoTracking()
            .Where(r => ids.Contains(r.SaleId))
            .GroupBy(r => r.SaleId)
            .Select(g => new { g.Key, Amount = g.Sum(r => r.TotalRefund) })
            .ToDictionaryAsync(x => x.Key, x => x.Amount, ct);
        var items = await db.SaleLines.AsNoTracking()
            .Where(l => ids.Contains(l.SaleId))
            .GroupBy(l => l.SaleId)
            .Select(g => new { g.Key, Quantity = g.Sum(l => l.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Quantity, ct);
        foreach (var sale in list)
        {
            sale.RefundedTotal = refunded.GetValueOrDefault(sale.Id);
            sale.ItemCount = items.GetValueOrDefault(sale.Id);
        }
        return list;
    }

    /// <summary>The lines of one sale, as they are now (returned quantities included).</summary>
    public async Task<List<SaleLine>> GetLinesAsync(int saleId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.SaleLines.AsNoTracking().Where(l => l.SaleId == saleId).OrderBy(l => l.Id).ToListAsync(ct);
    }

    /// <summary>
    /// Totals for the history screen's summary over the same dates, search and source as the list (every status, and
    /// not limited to the sales listed).
    /// </summary>
    public async Task<SalesSummary> GetSummaryAsync(DateTime from, DateTime to, string? text = null, bool? online = null, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = Filtered(db, from, to, text, online);
        var byStatus = await query
            .GroupBy(s => s.Status)
            .Select(g => new { Status = g.Key, Count = g.Count(), Total = g.Sum(s => s.Total) })
            .ToListAsync(ct);
        var completed = query.Where(s => s.Status == SaleStatus.Completed);
        var returned = await completed.CountAsync(s => db.Returns.Any(r => r.SaleId == s.Id), ct);
        var refunded = await db.Returns.Where(r => completed.Any(s => s.Id == r.SaleId)).SumAsync(r => (decimal?)r.TotalRefund, ct) ?? 0;

        var voided = byStatus.FirstOrDefault(x => x.Status == SaleStatus.Voided);
        return new SalesSummary(
            byStatus.Sum(x => x.Count), byStatus.Sum(x => x.Total),
            voided?.Count ?? 0, voided?.Total ?? 0,
            returned, refunded);
    }

    /// <summary>Sales in the dates, from the chosen source, matching the search text (any status).</summary>
    private static IQueryable<Sale> Filtered(PosDbContext db, DateTime from, DateTime to, string? text, bool? online)
    {
        var query = db.Sales.AsNoTracking().Where(s => s.CreatedAt >= from && s.CreatedAt < to);
        if (online is true) query = query.Where(s => s.Channel != SalesChannel.InStore);
        else if (online is false) query = query.Where(s => s.Channel == SalesChannel.InStore);
        if (SmartSearch.PhoneDigits(text) is { } digits)
        {
            var pattern = SmartSearch.LikePattern(digits);
            query = query.Where(s =>
                EF.Functions.Like(s.Customer!.Phone!.Replace(" ", "").Replace("-", "").Replace(".", "").Replace("+", ""), pattern, "\\") ||
                EF.Functions.Like(s.ReceiptNumber, pattern, "\\") ||
                EF.Functions.Like(s.DeliveryReference!, pattern, "\\"));
        }
        else
        {
            foreach (var term in SmartSearch.Terms(text))
            {
                var pattern = SmartSearch.LikePattern(term);
                query = query.Where(s =>
                    EF.Functions.Like(s.ReceiptNumber, pattern, "\\") ||
                    EF.Functions.Like(s.DeliveryReference!, pattern, "\\") ||
                    EF.Functions.Like(s.Courier!, pattern, "\\") ||
                    EF.Functions.Like(s.Notes!, pattern, "\\") ||
                    EF.Functions.Like(s.Customer!.FirstName, pattern, "\\") ||
                    EF.Functions.Like(s.Customer!.LastName, pattern, "\\") ||
                    EF.Functions.Like(s.Customer!.Phone!, pattern, "\\") ||
                    EF.Functions.Like(s.User!.FullName, pattern, "\\") ||
                    s.Lines.Any(l => EF.Functions.Like(l.ProductName, pattern, "\\") || EF.Functions.Like(l.Sku, pattern, "\\")));
            }
        }
        return query;
    }

    /// <summary>Voids a sale that has no returns: puts items and ingredients back in stock and reverses credit/points.</summary>
    public Task VoidSaleAsync(int saleId, int userId, string reason, CancellationToken ct = default) =>
        QueryHelpers.RetryOnTillConflictAsync(async () =>
        {
            await VoidOnceAsync(saleId, userId, reason, ct);
            return true;
        }, ct);

    private async Task VoidOnceAsync(int saleId, int userId, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException(Loc.T("Err.VoidReasonRequired"));

        await using var db = await factory.CreateDbContextAsync(ct);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.IsActive, ct);
        if (user is null || !Permissions.Has(user.Role, Permission.VoidSales))
            throw new BusinessRuleException(Loc.T("Err.OnlyManagersVoid"));

        var sale = await db.Sales
            .Include(s => s.Lines).ThenInclude(l => l.Product)
            .Include(s => s.Lines).ThenInclude(l => l.Parts).ThenInclude(p => p.Product)
            .Include(s => s.Payments)
            .Include(s => s.Customer)
            .Include(s => s.Shift)
            .FirstOrDefaultAsync(s => s.Id == saleId, ct)
            ?? throw new BusinessRuleException(Loc.T("Err.SaleNotFound"));

        if (sale.Status == SaleStatus.Voided) throw new BusinessRuleException(Loc.T("Err.AlreadyVoided"));
        if (sale.Lines.Any(l => l.ReturnedQuantity > 0))
            throw new BusinessRuleException(Loc.T("Err.ReturnedCantVoid"));
        if (sale.Shift is { Status: ShiftStatus.Closed })
            throw new BusinessRuleException(Loc.T("Err.VoidShiftClosed"));
        if (sale.DeliverySettlementId is not null)
            throw new BusinessRuleException(Loc.T("Err.VoidSettledDelivery"));

        foreach (var line in sale.Lines)
        {
            foreach (var product in StockLedger.Contents(line))
                StockLedger.Apply(db, product, line.Quantity, StockMovementType.Void, userId, sale.ReceiptNumber, "Sale voided");
            // Checked on save, so a return taken at another till meanwhile stops the void.
            db.Entry(line).Property(l => l.ReturnedQuantity).IsModified = true;
        }
        await IngredientLedger.PutBackAsync(db, sale.ReceiptNumber, StockMovementType.Sale, StockMovementType.Void, userId, "Sale voided", ct);

        if (sale.Customer is { } customer)
        {
            customer.StoreCredit += sale.Payments.Where(p => p.Method == PaymentMethod.StoreCredit).Sum(p => p.Amount);
            customer.LoyaltyPoints += sale.LoyaltyPointsRedeemed;
            customer.LoyaltyPoints = Math.Max(0, customer.LoyaltyPoints - sale.LoyaltyPointsEarned);
        }

        sale.Status = SaleStatus.Voided;
        sale.VoidedAt = DateTime.Now;
        sale.VoidedByUserId = userId;
        sale.VoidReason = reason.Trim();
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another till sold the same ingredients, or returned or voided this sale: look at it again from the start.
            throw new TillConflictException(Loc.T("Err.ConcurrentSale"));
        }
    }

    /// <summary>
    /// Erases a sale for good: its stock goes back on the shelf (ingredients too), store credit and points spent or earned on it are
    /// reversed, and the sale, its lines and payments are removed, so it is gone from history, the shift and reports.
    /// Only while its shift is open and nothing was returned or settled by a delivery company (as for a void). A sale
    /// voided earlier just disappears (its stock and balances were put back by the void). The stock history keeps the
    /// sale's movement and the one putting it back, so the stock still adds up; the receipt number is never reused.
    /// </summary>
    public Task DeleteSaleAsync(int saleId, int userId, CancellationToken ct = default) =>
        QueryHelpers.RetryOnTillConflictAsync(async () =>
        {
            await DeleteOnceAsync(saleId, userId, ct);
            return true;
        }, ct);

    private async Task DeleteOnceAsync(int saleId, int userId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.IsActive, ct);
        if (user is null || !Permissions.Has(user.Role, Permission.DeleteSales))
            throw new BusinessRuleException(Loc.T("Err.OnlyManagersDelete"));

        var sale = await db.Sales
            .Include(s => s.Lines).ThenInclude(l => l.Product)
            .Include(s => s.Lines).ThenInclude(l => l.Parts).ThenInclude(p => p.Product)
            .Include(s => s.Payments)
            .Include(s => s.Customer)
            .Include(s => s.Shift)
            .FirstOrDefaultAsync(s => s.Id == saleId, ct)
            ?? throw new BusinessRuleException(Loc.T("Err.SaleNotFound"));

        if (sale.Lines.Any(l => l.ReturnedQuantity > 0) || await db.Returns.AnyAsync(r => r.SaleId == saleId, ct))
            throw new BusinessRuleException(Loc.T("Err.ReturnedCantDelete"));
        if (sale.Shift is { Status: ShiftStatus.Closed })
            throw new BusinessRuleException(Loc.T("Err.DeleteShiftClosed"));
        if (sale.DeliverySettlementId is not null)
            throw new BusinessRuleException(Loc.T("Err.DeleteSettledDelivery"));

        if (sale.Status != SaleStatus.Voided)
        {
            foreach (var line in sale.Lines)
            foreach (var product in StockLedger.Contents(line))
                StockLedger.Apply(db, product, line.Quantity, StockMovementType.SaleDeleted, userId, sale.ReceiptNumber, "Sale deleted");
            await IngredientLedger.PutBackAsync(db, sale.ReceiptNumber, StockMovementType.Sale, StockMovementType.SaleDeleted, userId, "Sale deleted", ct);
            if (sale.Customer is { } customer)
            {
                customer.StoreCredit += sale.Payments.Where(p => p.Method == PaymentMethod.StoreCredit).Sum(p => p.Amount);
                customer.LoyaltyPoints += sale.LoyaltyPointsRedeemed;
                customer.LoyaltyPoints = Math.Max(0, customer.LoyaltyPoints - sale.LoyaltyPointsEarned);
            }
        }

        // Keep the day's highest deleted number, so the next sale doesn't take this one.
        var dash = sale.ReceiptNumber.LastIndexOf('-');
        if (dash > 0)
        {
            var key = DeletedReceiptKey + sale.ReceiptNumber[..(dash + 1)];
            var row = await db.AppState.FirstOrDefaultAsync(s => s.Key == key, ct);
            if (row is null) db.AppState.Add(new AppState { Key = key, Value = sale.ReceiptNumber });
            else row.Value = QueryHelpers.Later(row.Value, sale.ReceiptNumber)!;
        }

        // An order paid with it goes too, with its tickets and the record of items taken off it.
        var tickets = await db.KitchenTickets.Where(t => t.SaleId == saleId).ToListAsync(ct);
        db.KitchenTickets.RemoveRange(tickets);
        db.Orders.RemoveRange(await db.Orders.Where(o => o.SaleId == saleId).ToListAsync(ct));

        db.Sales.Remove(sale); // its lines and payments go with it
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A return, a settlement or another delete reached this sale first: look at it again from the start.
            throw new TillConflictException(Loc.T("Err.ConcurrentSale"));
        }
        catch (DbUpdateException ex) when (QueryHelpers.IsUniqueViolation(ex))
        {
            throw new TillConflictException(Loc.T("Err.ConcurrentSale")); // another till deleted a sale of the same day
        }
    }

    // ---- Held (parked) carts -------------------------------------------------------------

    public async Task<HeldSale> HoldAsync(string label, int userId, HeldCart cart, CancellationToken ct = default)
    {
        if (cart.Lines.Count == 0) throw new BusinessRuleException(Loc.T("Err.HoldEmpty"));
        await using var db = await factory.CreateDbContextAsync(ct);
        var held = new HeldSale
        {
            Label = string.IsNullOrWhiteSpace(label) ? $"Held {DateTime.Now:HH:mm}" : label.Trim(),
            UserId = userId,
            CustomerId = cart.CustomerId,
            CreatedAt = DateTime.Now,
            Payload = JsonSerializer.Serialize(cart),
        };
        db.HeldSales.Add(held);
        await db.SaveChangesAsync(ct);
        return held;
    }

    public async Task<List<HeldSale>> GetHeldAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.HeldSales.AsNoTracking().OrderBy(h => h.CreatedAt).ToListAsync(ct);
    }

    /// <summary>Returns the cart and deletes the held record.</summary>
    /// <summary>Reads a held cart without taking it off hold (to load its items before <see cref="ResumeAsync"/>).</summary>
    public async Task<HeldCart> PeekHeldAsync(int heldSaleId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var payload = await db.HeldSales.AsNoTracking().Where(h => h.Id == heldSaleId).Select(h => h.Payload).FirstOrDefaultAsync(ct)
            ?? throw new BusinessRuleException(Loc.T("Err.HeldNotFound"));
        return JsonSerializer.Deserialize<HeldCart>(payload) ?? throw new BusinessRuleException(Loc.T("Err.HeldCorrupt"));
    }

    /// <summary>Takes a cart off hold and returns it; fails if another till already resumed it.</summary>
    public async Task<HeldCart> ResumeAsync(int heldSaleId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var held = await db.HeldSales.FindAsync([heldSaleId], ct) ?? throw new BusinessRuleException(Loc.T("Err.HeldNotFound"));
        var cart = JsonSerializer.Deserialize<HeldCart>(held.Payload) ?? throw new BusinessRuleException(Loc.T("Err.HeldCorrupt"));
        db.HeldSales.Remove(held);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException(Loc.T("Err.HeldNotFound")); // another till resumed it a moment earlier
        }
        return cart;
    }

    public async Task DeleteHeldAsync(int heldSaleId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.HeldSales.Where(h => h.Id == heldSaleId).ExecuteDeleteAsync(ct);
    }

    /// <summary>A sale with its lines and payments in the order they were added (the receipt's order).</summary>
    internal static IQueryable<Sale> SaleQuery(PosDbContext db) =>
        db.Sales.AsNoTracking()
            .Include(s => s.Lines.OrderBy(l => l.Id))
            .Include(s => s.Payments.OrderBy(p => p.Id))
            .Include(s => s.Customer)
            .Include(s => s.User)
            .Include(s => s.Server)
            .AsSplitQuery();
}
