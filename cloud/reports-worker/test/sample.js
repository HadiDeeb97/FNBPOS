// Made-up reports in the format the POS uploads, for trying the site locally (npm run seed), for the preview and for the
// tests. The real ones are built by UniPos.Data's OnlineReportsBuilder. The numbers follow a seeded random walk,
// so they look like a real restaurant's week and are the same every run.

const pad = (n) => String(n).padStart(2, "0");
const isoDate = (d) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
const isoTime = (d) => `${isoDate(d)}T${pad(d.getHours())}:${pad(d.getMinutes())}:00`;
const round2 = (n) => Math.round(n * 100) / 100;

function random(seed) {
  let s = seed >>> 0;
  return () => ((s = (s * 1664525 + 1013904223) >>> 0) / 4294967296);
}

const CATEGORIES = [["Mains", 0.34, 0.66], ["Starters", 0.14, 0.7], ["Pizza", 0.16, 0.72], ["Drinks", 0.16, 0.74], ["Coffee", 0.11, 0.8], ["Desserts", 0.09, 0.68]];
const PRODUCTS = [
  ["Classic burger", "Mains", 11], ["Margherita pizza", "Pizza", 12], ["Cappuccino", "Coffee", 4.5], ["Caesar salad", "Starters", 9],
  ["Grilled salmon", "Mains", 21], ["Cola", "Drinks", 2.5], ["Burger meal", "Mains", 14.5], ["Fresh orange juice", "Drinks", 5],
  ["Lentil soup", "Starters", 6], ["Cheesecake", "Desserts", 7], ["Espresso", "Coffee", 3], ["Pepperoni pizza", "Pizza", 14],
];
const OPTIONS = ["Large \u00b7 Oat milk", "No onions", "Extra cheese", ""];
const HOURS = [10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22];
const HOUR_WEIGHT = [0.3, 0.4, 0.9, 1.3, 1.1, 0.6, 0.4, 0.45, 0.7, 1.2, 1.5, 1.2, 0.6];
const WEEKDAY_WEIGHT = [0.8, 0.85, 0.9, 0.95, 1.1, 1.35, 0.7]; // Monday first

function dayTotal(date, rnd) {
  const wd = (date.getDay() + 6) % 7;
  return 880 * WEEKDAY_WEIGHT[wd] * (0.85 + rnd() * 0.3);
}

function rows(list, total) {
  const sum = list.reduce((s, r) => s + r.amount, 0) || 1;
  return list.map((r) => ({ ...r, amount: round2((r.amount / sum) * total), profit: r.profit !== undefined ? round2((r.profit / sum) * total) : undefined, share: Math.round((r.amount / sum) * 1000) / 10 }));
}

function period(from, to, now, scale = 1, seed = 1) {
  const rnd = random(seed);
  const days = [];
  const last = to < now ? to : now;
  for (let d = new Date(from); d <= last; d.setDate(d.getDate() + 1)) {
    const isToday = isoDate(d) === isoDate(now);
    const part = isToday ? Math.min(1, Math.max(0.15, (now.getHours() - 9) / 12)) : 1;
    const total = round2(dayTotal(d, rnd) * part * scale);
    const count = Math.max(1, Math.round(total / 26));
    days.push({ date: isoDate(d), count, total, profit: round2(total * (0.66 + rnd() * 0.05)) });
  }
  const totalSales = round2(days.reduce((s, d) => s + d.total, 0));
  const transactions = days.reduce((s, d) => s + d.count, 0);
  const profit = round2(days.reduce((s, d) => s + d.profit, 0));
  const refunds = round2(totalSales * 0.009);
  const netRevenue = round2(totalSales - refunds);
  const single = days.length <= 1;
  const byHour = HOURS.filter((h) => !single || h <= Math.max(10, now.getHours())).map((hour, i) => {
    const total = round2((totalSales / 9.7) * HOUR_WEIGHT[i] * (0.8 + rnd() * 0.4));
    return { hour, count: Math.max(1, Math.round(total / 26)), total };
  });
  const heatmap = [];
  if (!single) {
    for (let wd = 0; wd < 7; wd++) {
      HOURS.forEach((hour, i) => {
        const total = round2((totalSales / 70) * WEEKDAY_WEIGHT[wd] * HOUR_WEIGHT[i] * (0.6 + rnd() * 0.8));
        heatmap.push({ weekday: wd, hour, count: Math.max(1, Math.round(total / 26)), total });
      });
    }
  }
  return {
    from: isoDate(from),
    to: isoDate(new Date(to.getFullYear(), to.getMonth(), to.getDate())),
    totals: {
      totalSales, grossSales: round2(totalSales * 1.06), discounts: round2(totalSales * 0.06), tax: 0, netRevenue,
      costOfGoods: round2(netRevenue - profit), grossProfit: profit, marginPercent: netRevenue ? Math.round((profit / netRevenue) * 1000) / 10 : 0,
      transactions, itemsSold: Math.round(transactions * 1.9), averageBasket: transactions ? round2(totalSales / transactions) : 0,
      refunds, returnsCount: Math.round(transactions * 0.025), voidedCount: Math.round(transactions * 0.01), deliveryFees: round2(transactions * 0.4),
      serviceCharges: round2(totalSales * 0.06), cardTips: round2(totalSales * 0.018),
    },
    change: { sales: 8.6, transactions: 4.2, profit: 11.3 },
    byDay: days,
    byHour,
    previousByDay: single ? [] : days.map((d, i) => {
      const span = Math.round((to - from) / 86400000) + 1;
      const date = new Date(from.getFullYear(), from.getMonth(), from.getDate() - span + i);
      return { ...d, date: isoDate(date), total: round2(d.total * (0.82 + rnd() * 0.25)), profit: round2(d.profit * 0.9) };
    }),
    previousByHour: single ? byHour.map((h) => ({ ...h, total: round2(h.total * (0.7 + rnd() * 0.5)) })) : [],
    heatmap,
    customers: { sales: Math.round(transactions * 0.42), customers: Math.round(transactions * 0.36), returning: Math.round(transactions * 0.21) },
    payments: rows([{ name: "Cash", amount: 55, count: Math.round(transactions * 0.6) }, { name: "Card", amount: 31, count: Math.round(transactions * 0.3) }, { name: "Whish Money", amount: 14, count: Math.round(transactions * 0.1) }], totalSales),
    channels: rows([{ name: "In store", amount: 82, count: Math.round(transactions * 0.85) }, { name: "WhatsApp", amount: 12, count: Math.round(transactions * 0.1) }, { name: "Instagram", amount: 6, count: Math.round(transactions * 0.05) }], totalSales),
    categories: rows(CATEGORIES.map(([name, w, m]) => ({ name, qty: Math.round(transactions * 1.9 * w), amount: w, profit: w * m })), netRevenue),
    products: PRODUCTS.map(([name, , price], i) => {
      const qty = Math.max(1, Math.round((transactions * 1.9 * (0.16 - i * 0.011)) * (0.8 + rnd() * 0.4)));
      const amount = round2(qty * price * 0.94);
      return { name, qty, amount, count: qty, profit: round2(amount * 0.69), share: 0, previousQty: Math.round(qty * (0.7 + rnd() * 0.6)), previousAmount: round2(amount * (0.7 + rnd() * 0.6)) };
    }).sort((a, b) => b.qty - a.qty),
    cashiers: rows([{ name: "Maya Haddad", amount: 58, count: Math.round(transactions * 0.58), qty: 0 }, { name: "Karim Saleh", amount: 42, count: Math.round(transactions * 0.42), qty: 0 }], totalSales),
    options: [["Size: Large", 0.34, 1], ["Milk: Oat milk", 0.12, 0.8], ["Extras: Extra cheese", 0.1, 1.5], ["Remove: No onions", 0.09, 0], ["Extras: Extra beef", 0.05, 3]]
      .map(([name, w, price]) => ({ name, qty: Math.max(1, Math.round(transactions * w)), amount: round2(Math.round(transactions * w) * price), count: 0, profit: 0, share: 0 })),
    combos: [["Main", "Classic burger", 0.06], ["Main", "Chicken burger", 0.03], ["Drink", "Cola", 0.05], ["Drink", "Fresh orange juice", 0.04]]
      .map(([part, item, w]) => ({ combo: "Burger meal", part, item, qty: Math.max(1, Math.round(transactions * w)) })),
    orderTypes: rows([{ name: "Eat in", amount: 64, count: Math.round(transactions * 0.55) }, { name: "Takeaway", amount: 22, count: Math.round(transactions * 0.31) }, { name: "Delivery", amount: 14, count: Math.round(transactions * 0.14) }], totalSales),
    tables: Array.from({ length: 10 }, (_, i) => {
      const bills = Math.max(1, Math.round((transactions * 0.5 * (1.4 - i * 0.09)) / 10));
      const guests = i === 8 ? 0 : Math.round(bills * (1.8 + rnd()));
      const total = round2(bills * (30 + rnd() * 20));
      return { name: i < 7 ? `Table ${i + 1}` : `Terrace ${i - 6}`, bills, guests, total, perGuest: guests ? round2(total / guests) : undefined, tips: round2(total * 0.03) };
    }),
    servers: [["Walid Nassar", 0.3], ["Lea Khoury", 0.26], ["Maya Haddad", 0.44]].map(([name, w]) => {
      const bills = Math.max(1, Math.round(transactions * w));
      const guests = Math.round(bills * 1.6);
      return { name, bills, guests, total: round2(totalSales * w), perGuest: round2((totalSales * w) / guests), tips: round2(totalSales * 0.018 * w) };
    }),
    reductions: [{ name: "Happy hour", qty: Math.round(transactions * 0.2), amount: round2(totalSales * 0.03) }, { name: "Discounts", qty: Math.round(transactions * 0.08), amount: round2(totalSales * 0.025) }],
    removed: {
      items: 3, amount: 37.5, cancelledOrders: 1,
      byUser: [{ name: "Walid Nassar", qty: 2, amount: 32, count: 2, profit: 0, share: 85.3 }, { name: "Maya Haddad", qty: 1, amount: 5.5, count: 1, profit: 0, share: 14.7 }],
      last: [{ time: isoTime(new Date(last.getTime() + 20.4 * 3600000)), item: "Grilled salmon", qty: 1, amount: 21, reason: "Sent back, overcooked", by: "Walid Nassar", approvedBy: "Karim Saleh" },
        { time: isoTime(new Date(last.getTime() + 13.2 * 3600000)), item: "Classic burger", qty: 1, amount: 11, reason: "Ordered twice", by: "Walid Nassar", approvedBy: "Karim Saleh" }],
    },
    foodCost: {
      items: round2(netRevenue - profit), itemsPercent: 31.2, waste: round2(totalSales * 0.012), missing: round2(totalSales * 0.006), total: round2(netRevenue - profit + totalSales * 0.018), totalPercent: 33.1,
      wasteByReason: rows([{ name: "Expired or spoiled", amount: 60, count: 4 }, { name: "Burnt or made wrong", amount: 28, count: 3 }, { name: "Staff meal", amount: 12, count: 2 }], totalSales * 0.012),
      ingredients: [["Beef", "12.4 kg", 0.3], ["Salmon", "3.2 kg", 0.22], ["Mozzarella", "6.1 kg", 0.16], ["Milk", "18 l", 0.09], ["Coffee beans", "2.4 kg", 0.08], ["Flour", "14 kg", 0.05]]
        .map(([name, used, w]) => ({ name, used, cost: round2((netRevenue - profit) * w) })),
    },
    returnsByReason: [{ name: "Cold when it arrived", qty: 0, amount: round2(refunds * 0.6), count: 3, profit: 0, share: 60 }, { name: "Wrong order", qty: 0, amount: round2(refunds * 0.4), count: 2, profit: 0, share: 40 }],
    topReturned: [{ name: "Margherita pizza", qty: 2, amount: 24, count: 2, profit: 0, share: 0 }, { name: "Grilled salmon", qty: 1, amount: 21, count: 1, profit: 0, share: 0 }],
    refundsByMethod: [{ name: "Cash", qty: 0, amount: round2(refunds * 0.7), count: 3, profit: 0, share: 70 }, { name: "Store credit", qty: 0, amount: round2(refunds * 0.3), count: 2, profit: 0, share: 30 }],
    settlements: single ? [] : [{ date: isoTime(new Date(to.getTime() - 86400000)), courier: "Toters", method: "Cash", orders: 6, expected: 214, received: 209 }, { date: isoTime(new Date(to.getTime() - 3 * 86400000)), courier: "Wakilni", method: "Cash", orders: 4, expected: 158, received: 158 }],
    drawerCloses: single ? [] : [{ closedAt: isoTime(new Date(to.getTime() - 86400000 + 21 * 3600000)), cashier: "Maya Haddad", expected: 1240, counted: 1236, expectedLbp: 4500000, countedLbp: 4500000 }],
  };
}

/** The items counted in stock, as the POS's item list (CatalogDoc). */
export function sampleCatalog() {
  const rnd = random(7);
  const items = [["Cola", "Drinks", 2.5], ["Diet cola", "Drinks", 2.5], ["Sparkling water", "Drinks", 2], ["Still water 0.5 l", "Drinks", 1], ["Still water 1.5 l", "Drinks", 2], ["Lemonade can", "Drinks", 2.5],
    ["Iced tea peach", "Drinks", 3], ["Local beer", "Beer", 5], ["Imported beer", "Beer", 6], ["Non-alcoholic beer", "Beer", 4], ["House red, bottle", "Wine", 28], ["House white, bottle", "Wine", 28],
    ["Chocolate bar", "Snacks", 2], ["Salted chips", "Snacks", 1.5], ["Protein cookie", "Snacks", 3.5], ["Coffee beans 250 g", "To take home", 12], ["عصير رمان", "Drinks", 4]];
  return {
    part: 0, parts: 1,
    items: items.map(([n, c, p], i) => ({ n, c, p, k: String(10001 + i), b: `62${String(1000000000 + i * 97)}`, q: Math.max(0, Math.round(rnd() * 60) - (rnd() < 0.2 ? 60 : 0)), r: 12, s: Math.round(rnd() * 90) }))
      .sort((a, b) => a.n.localeCompare(b.n)),
  };
}

export function sampleDocs(now = new Date()) {
  const today = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  const days = (n) => new Date(today.getFullYear(), today.getMonth(), today.getDate() + n);
  const monday = days(-((7 + today.getDay() - 1) % 7));
  const monthStart = new Date(today.getFullYear(), today.getMonth(), 1);
  const lastMonthStart = new Date(today.getFullYear(), today.getMonth() - 1, 1);
  const lastMonthEnd = new Date(today.getFullYear(), today.getMonth(), 0);
  const rnd = random(42);

  const trend14 = [];
  for (let i = 13; i >= 0; i--) {
    const d = days(-i);
    const total = round2(dayTotal(d, rnd) * (i === 0 ? Math.min(1, Math.max(0.15, (now.getHours() - 9) / 12)) : 1));
    trend14.push({ date: isoDate(d), count: Math.round(total / 26), total, profit: round2(total * 0.68) });
  }

  const docs = {
    store: { name: "Rami's Kitchen", currency: "$", lbp: true, lbpRate: 89500, language: "en", monthlyTarget: 30000 },
    live: {
      openDrawers: [
        { till: "Front till", cashier: "Maya Haddad", openedAt: isoTime(new Date(today.getTime() + 9.5 * 3600000)), sales: 23, expectedCash: 412.5, expectedCashLbp: 2300000, totalSales: 1084 },
        { till: "Back till", cashier: "Karim Saleh", openedAt: isoTime(new Date(today.getTime() + 13 * 3600000)), sales: 9, expectedCash: 186, expectedCashLbp: 900000, totalSales: 438 },
      ],
      recentSales: Array.from({ length: 50 }, (_, i) => {
        const lines = Array.from({ length: 1 + (i % 3) }, (_, j) => {
          const p = PRODUCTS[(i * 3 + j) % PRODUCTS.length];
          return { product: p[0], options: OPTIONS[(i + j) % 4], qty: 1 + ((i + j) % 2), amount: p[2] * (1 + ((i + j) % 2)) };
        });
        return {
          receipt: `R-${String(10450 - i).padStart(6, "0")}`, time: isoTime(new Date(now.getTime() - i * 23 * 60000)),
          cashier: i % 3 ? "Maya Haddad" : "Karim Saleh", total: lines.reduce((s, l) => s + l.amount, 0), items: lines.reduce((s, l) => s + l.qty, 0),
          status: i === 4 ? "voided" : "completed", channel: i % 7 === 0 ? "WhatsApp" : i % 11 === 0 ? "Instagram" : undefined, lines,
          type: i % 7 === 0 || i % 11 === 0 ? "Delivery" : i % 3 ? "Eat in" : "Takeaway", table: i % 3 && i % 7 && i % 11 ? `Table ${1 + (i % 7)}` : undefined,
        };
      }),
      recentCloses: Array.from({ length: 14 }, (_, i) => {
        const expected = round2(900 + rnd() * 600);
        const diff = [0, -5, 0, 2, -12, 0, 0, 5, -3, 0, 0, -1, 10, 0][i];
        return { closedAt: isoTime(new Date(today.getTime() - (i + 1) * 86400000 + 21 * 3600000)), cashier: i % 2 ? "Karim Saleh" : "Maya Haddad", till: i % 2 ? "Back till" : "Front till",
          expected, counted: round2(expected + diff), expectedLbp: 4500000, countedLbp: 4500000 + (i === 4 ? -100000 : 0) };
      }),
      lowStockCount: 4,
      outOfStockCount: 1,
      trend14,
      openOrders: {
        count: 4, total: 163.5, guests: 9,
        orders: [["Table 4", 81, "Walid Nassar", 4, 7, 72.5, true, 74], ["Table 2", 84, "Lea Khoury", 2, 4, 41, false, 38], ["Terrace 1", 86, "Walid Nassar", 3, 5, 38.5, false, 21], [undefined, 88, "Maya Haddad", 0, 2, 11.5, false, 6]]
          .map(([table, number, server, guests, items, total, billPrinted, minutes]) => ({ table, number, type: "Eat in", server, guests, items, total, billPrinted, openedAt: isoTime(new Date(now.getTime() - minutes * 60000)) })),
      },
    },
    stock: {
      skus: 17, units: 512, costValue: 1184.5, retailValue: 2790, lowStockCount: 4, outOfStockCount: 1, slowSinceDays: 60,
      byCategory: rows([{ name: "Wine", qty: 34, amount: 46 }, { name: "Drinks", qty: 310, amount: 30 }, { name: "Beer", qty: 120, amount: 17 }, { name: "Snacks", qty: 48, amount: 7 }], 1184.5),
      lowStock: [
        { product: "Cola", sku: "10001", stock: 9, reorder: 24, sold30: 160, daysLeft: 1 },
        { product: "Local beer", sku: "10008", stock: 0, reorder: 12, sold30: 84, daysLeft: 0 },
        { product: "Still water 0.5 l", sku: "10004", stock: 20, reorder: 24, sold30: 62, daysLeft: 9 },
        { product: "Protein cookie", sku: "10015", stock: 3, reorder: 6, sold30: 0 },
      ],
      slowMovers: [
        { product: "House white, bottle", stock: 9, value: 99, lastSold: isoTime(days(-71)) },
        { product: "Non-alcoholic beer", stock: 22, value: 44, lastSold: null },
      ],
      ingredients: {
        count: 46, value: 1930, belowZero: 1,
        low: [{ name: "Mozzarella", stock: "-0.4 kg", lowAt: "2 kg", belowZero: true }, { name: "Burger bun", stock: "18 pcs", lowAt: "48 pcs", belowZero: false }, { name: "Milk", stock: "4.5 l", lowAt: "10 l", belowZero: false }],
      },
    },
    "period:today": period(today, today, now, 1, 11),
    "period:yesterday": period(days(-1), days(-1), now, 1, 12),
    "period:week": period(monday, today, now, 1, 13),
    "period:lastweek": period(new Date(monday.getTime() - 7 * 86400000), new Date(monday.getTime() - 86400000), now, 1, 14),
    "period:month": period(monthStart, today, now, 1, 15),
    "period:lastmonth": period(lastMonthStart, lastMonthEnd, now, 1, 16),
    "period:year": period(new Date(today.getFullYear(), 0, 1), today, now, 1, 17),
  };
  docs["catalog:0"] = sampleCatalog();
  for (let i = 1; i <= 20; i++) docs[`day:${isoDate(days(-i))}`] = period(days(-i), days(-i), now, 1, 100 + i);
  for (let i = 1; i <= 3; i++) {
    const start = new Date(today.getFullYear(), today.getMonth() - i, 1);
    docs[`month:${isoDate(start).slice(0, 7)}`] = period(start, new Date(today.getFullYear(), today.getMonth() - i + 1, 0), now, 1, 200 + i);
  }
  return docs;
}
