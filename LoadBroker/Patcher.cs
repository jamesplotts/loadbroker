using System;
using System.Collections.Generic;
using System.Linq;
using Game.Events;
using HarmonyLib;
using Model;
using Model.Ops;
using UI.Builder;
using UI.CompanyWindow;

namespace LoadBroker
{
    internal static class Patcher
    {
        private static Harmony _harmony;

        public static void Patch(string id)
        {
            _harmony = new Harmony(id);
            try
            {
                _harmony.PatchAll(typeof(Patcher).Assembly);
                ModEntry.Log?.Info("LoadBroker: patched the interchange price list, interchange service and the sell field.");
            }
            catch (Exception ex)
            {
                // A game update renamed something: leave the game untouched.
                _harmony.UnpatchAll(id);
                _harmony = null;
                ModEntry.Log?.Error("LoadBroker: patching failed, mod inactive: " + ex.Message);
            }
        }

        public static void Unpatch()
        {
            _harmony?.UnpatchAll(_harmony.Id);
            _harmony = null;
        }
    }

    // The Via Interchange price list on the Locations tab: the game's table as it is, with a
    // column of + buttons beside it, one per load row. The game's rows are all 24 px high.
    [HarmonyPatch(typeof(InterchangedIndustryLoader), nameof(InterchangedIndustryLoader.BuildTable))]
    internal static class PriceTablePatch
    {
        private const float RowHeight = 24f;
        private const float ButtonColumn = 28f;
        private static bool _inside;

        private static bool Prefix(UIPanelBuilder builder, List<InterchangedIndustryLoader> loaders, float tableWidth)
        {
            if (_inside || loaders == null || loaders.Count == 0)
                return true;
            try
            {
                float table = tableWidth - ButtonColumn - 4f;
                builder.HStack(h =>
                {
                    h.VStack(v =>
                    {
                        _inside = true;
                        try { InterchangedIndustryLoader.BuildTable(v, loaders, table); }
                        finally { _inside = false; }
                    }).Width(table);
                    h.VStack(v => Buttons(v, loaders)).Width(ButtonColumn);
                });
                return false;
            }
            catch (Exception ex)
            {
                _inside = false;
                ModEntry.Log?.Error("LoadBroker: price list: " + ex);
                return true;
            }
        }

        // Same grouping and order as the game's table: suppliers by name, loads by description.
        private static void Buttons(UIPanelBuilder v, List<InterchangedIndustryLoader> loaders)
        {
            v.RebuildOnEvent<BalanceDidChange>();
            var groups = loaders.GroupBy(l => l.name).OrderBy(g => g.Key);
            foreach (var group in groups)
            {
                v.Spacer(RowHeight); // supplier heading
                foreach (InterchangedIndustryLoader loader in group.OrderBy(l => l.load.description))
                {
                    bool can = Broker.CanOrder(loader, out string why);
                    int price = Broker.Price(loader);
                    int pending = Broker.CountPending(loader);
                    string message = $"Order one car of {loader.load.description} from {loader.name} for {price:C0}. " +
                                     "A loaded car from the connecting railroad comes in on this interchange in one to three days.";
                    if (pending > 0)
                        message += $"\n\nOn order: {pending}.";
                    if (!can)
                        message += "\n\n" + why;
                    InterchangedIndustryLoader target = loader;
                    v.AddButtonCompact("+", () =>
                        {
                            Broker.Order(target);
                            v.Rebuild();
                        })
                        .Width(ButtonColumn).Height(RowHeight)
                        .Disable(!can)
                        .Tooltip("Load Broker", message);
                }
            }
            v.Spacer(RowHeight); // "Prices include ... handling" footer
        }
    }

    // Each service: put due broker orders in before the interchange fills its orders, then lease
    // whatever came in.
    [HarmonyPatch(typeof(Interchange), nameof(Interchange.ServeInterchange))]
    internal static class ServeInterchangePatch
    {
        private static void Prefix(Interchange __instance)
        {
            try { Broker.AddDueOrders(__instance); }
            catch (Exception ex) { ModEntry.Log?.Error("LoadBroker: adding orders: " + ex); }
        }

        private static void Postfix()
        {
            try { Broker.LeaseArrivals(); }
            catch (Exception ex) { ModEntry.Log?.Error("LoadBroker: leasing arrivals: " + ex); }
        }
    }

    // A leased car belongs to the connecting railroad: no selling it.
    [HarmonyPatch(typeof(BuilderExtensions), nameof(BuilderExtensions.AddSellDestination))]
    internal static class SellDestinationPatch
    {
        private static bool Prefix(UIPanelBuilder builder, Car car)
        {
            if (!Broker.IsLeased(car))
                return true;
            builder.AddField("Sell Destination", "Leased (Load Broker)")
                .Tooltip("Leased Car", "This car belongs to the connecting railroad. When it's empty it goes back through the interchange it came in on, at no charge.");
            return false;
        }
    }
}
