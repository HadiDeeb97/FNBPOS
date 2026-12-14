namespace UniPos.Core.Security;

public enum Permission
{
    Sell,
    ProcessReturns,
    ManageCustomers,
    ViewProducts,
    ManageProducts,
    ManageInventory,
    ManagePurchasing,
    ViewReports,
    VoidSales,
    AdjustStoreCredit,
    OverrideDiscountLimit,

    /// <summary>Refund card or wallet payments in cash.</summary>
    OverrideRefundMethod,
    /// <summary>Create and edit any account, including managers and admins.</summary>
    ManageUsers,

    /// <summary>Create and edit cashier accounts only.</summary>
    ManageCashiers,
    ManageSettings,
    ViewAllShifts,

    /// <summary>Change the LBP exchange rate.</summary>
    ChangeExchangeRate,

    /// <summary>Change the store logo (the app icon).</summary>
    ManageBranding,

    /// <summary>See how much a customer has spent in total (cashiers only see individual receipts).</summary>
    ViewCustomerSpending,

    /// <summary>Mark delivery-company money as received by bank transfer (no cash in the drawer).</summary>
    SettleByTransfer,

    /// <summary>Erase a sale for good (stock back, balances reversed, the sale gone from history and reports).</summary>
    DeleteSales,

    /// <summary>Take items that were already sent to the kitchen off an open order, or cancel the order.</summary>
    VoidSentItems,

    /// <summary>Take the service charge off an order.</summary>
    RemoveServiceCharge,

    /// <summary>Take payments and run a cash drawer. Waiters take orders without it.</summary>
    TakePayments,

    /// <summary>Change the floor plan: areas and tables.</summary>
    ManageTables,
}

public static class Permissions
{
    private static readonly HashSet<Permission> WaiterPermissions = [Permission.Sell];

    // Refunds are for managers: food can't come back to the shelf, so a refund is money out of the drawer.
    private static readonly HashSet<Permission> CashierPermissions =
    [
        Permission.Sell,
        Permission.TakePayments,
        Permission.ManageCustomers,
        Permission.ViewProducts,
    ];

    private static readonly HashSet<Permission> ManagerPermissions =
    [
        .. CashierPermissions,
        Permission.ProcessReturns,
        Permission.ManageProducts,
        Permission.ManageInventory,
        Permission.ManagePurchasing,
        Permission.ViewReports,
        Permission.VoidSales,
        Permission.AdjustStoreCredit,
        Permission.OverrideDiscountLimit,
        Permission.OverrideRefundMethod,
        Permission.ViewAllShifts,
        Permission.ChangeExchangeRate,
        Permission.ManageBranding,
        Permission.ManageCashiers,
        Permission.ViewCustomerSpending,
        Permission.SettleByTransfer,
        Permission.DeleteSales,
        Permission.VoidSentItems,
        Permission.RemoveServiceCharge,
        Permission.ManageTables,
    ];

    public static bool Has(UserRole role, Permission permission) => role switch
    {
        UserRole.Admin => true,
        UserRole.Manager => ManagerPermissions.Contains(permission),
        UserRole.Cashier => CashierPermissions.Contains(permission),
        UserRole.Waiter => WaiterPermissions.Contains(permission),
        _ => false,
    };
}
