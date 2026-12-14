namespace UniPos.Core.Features;

/// <summary>
/// A part of the program a store can switch on or off. Each venue has sensible defaults (<see cref="Presets"/>); an
/// admin can change any of them for the whole store, and some for one till only (<see cref="FeatureCatalog.CanVaryByTill"/>).
/// Stored by name, so new ones can be added anywhere in the list.
/// </summary>
public enum Feature
{
    /// <summary>Online orders (WhatsApp, Instagram, phone...) with a delivery fee and delivery company, and the Deliveries page.</summary>
    Delivery,

    /// <summary>Suppliers and purchase orders.</summary>
    Purchasing,

    /// <summary>Each order prints a ticket at the kitchen, bar or drinks printer of its items, and the Kitchen page lists them.</summary>
    KitchenTickets,

    /// <summary>Each order gets a number for the day (1, 2, 3...), printed big on the receipt and the tickets, to call it out.</summary>
    OrderNumbers,

    /// <summary>The register asks "eat in" or "takeaway", printed on the tickets so the kitchen packs it.</summary>
    Takeaway,

    /// <summary>Orders that stay open and are paid later, with a printed bill that can be split.</summary>
    OpenOrders,

    /// <summary>A percentage added to eat-in orders.</summary>
    ServiceCharge,

    /// <summary>Tips on card payments, paid out of the drawer when the shift closes.</summary>
    Tips,

    /// <summary>A floor plan of the tables; an order sits at one. Needs open orders.</summary>
    Tables,

    /// <summary>Starters, mains and desserts: later courses wait until they are fired. Needs open orders.</summary>
    Courses,

    /// <summary>Cheaper at certain hours, and menus served only at certain hours.</summary>
    HappyHour,

    /// <summary>Items can have another price for takeaway or delivery.</summary>
    OrderTypePrices,

    /// <summary>Several items sold together at one price.</summary>
    Combos,

    /// <summary>The till asks the customer's age before selling alcohol or tobacco.</summary>
    AgeCheck,

    /// <summary>Ingredients in stock, used up by the recipes of what is sold, with a waste log.</summary>
    Recipes,
}

/// <summary>The kind of place the POS runs in; it decides which features are on until an admin changes them.</summary>
public enum Venue
{
    /// <summary>Every feature on except the service charge and the ones that do nothing until they are set up; the manager picks.</summary>
    Custom = 0,

    /// <summary>Crepe shop, fast food, juice bar: order and pay at the counter.</summary>
    CounterService = 1,

    /// <summary>Café or bakery.</summary>
    Cafe = 2,

    Restaurant = 3,
    Bar = 4,
    FoodTruck = 5,
}

public static class FeatureCatalog
{
    public static IReadOnlyList<Feature> All { get; } = Enum.GetValues<Feature>();

    /// <summary>
    /// Features one till may have differently from the rest of the store (a till by the phone takes online orders, the
    /// bar's till doesn't). The others belong to the store's own records, so every till sees the same.
    /// </summary>
    public static bool CanVaryByTill(Feature feature) => feature is Feature.Delivery or Feature.Takeaway;
}

/// <summary>Which features each kind of place starts with.</summary>
public static class Presets
{
    /// <summary>In the order the setup screen offers them.</summary>
    public static IReadOnlyList<Venue> All { get; } =
        [Venue.CounterService, Venue.Cafe, Venue.Restaurant, Venue.Bar, Venue.FoodTruck, Venue.Custom];

    /// <summary>Whether <paramref name="feature"/> is on for <paramref name="venue"/>; a store not set up yet starts like <see cref="Venue.Custom"/>.</summary>
    public static bool IsOn(Venue? venue, Feature feature) => (venue, feature) switch
    {
        // Drinks are served on the spot; a food truck moves and buys at the market.
        (Venue.Bar, Feature.Delivery) => false,
        (Venue.FoodTruck, Feature.Delivery) => false,
        (Venue.FoodTruck, Feature.Purchasing) => false,
        // At a bar the drinks are served on the spot; a restaurant's tables come with their own numbers.
        (Venue.Bar, Feature.Takeaway) => false,
        (Venue.Bar, Feature.OrderNumbers) => false,
        (Venue.Restaurant, Feature.OrderNumbers) => false,
        // Counter service: everyone pays when they order.
        (Venue.CounterService or Venue.FoodTruck, Feature.OpenOrders or Feature.ServiceCharge or Feature.Tips) => false,
        // Tables and courses are for being served; a café or a bar with table service switches tables on.
        (Venue.CounterService or Venue.Cafe or Venue.Bar or Venue.FoodTruck, Feature.Tables or Feature.Courses) => false,
        // These do nothing until somebody sets them up (hours, second prices, combos, recipes, what is restricted): on where they are usual.
        (Venue.Bar, Feature.HappyHour or Feature.AgeCheck) => true,
        (Venue.CounterService or Venue.FoodTruck, Feature.Combos) => true,
        (Venue.Restaurant or Venue.Cafe, Feature.Recipes) => true,
        (_, Feature.Recipes) => false,
        (_, Feature.HappyHour or Feature.OrderTypePrices or Feature.Combos or Feature.AgeCheck) => false,
        // Money added to the customer's bill is never a surprise: only where the kind of place was chosen and usually has it.
        (null or Venue.Custom, Feature.ServiceCharge) => false,
        _ => true,
    };
}
