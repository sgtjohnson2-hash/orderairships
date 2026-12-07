using Atlas.XUnit;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace OrderAirships.Tests;

/// <summary>The mod loads cleanly: everything it ships is registered, resolves, and has English text.</summary>
[AtlasWorld]
public class ContentScenarios : AtlasScenarioBase
{
    private ICoreAPI Api => World.Api;

    [AtlasScenario]
    public void Boot_logs_no_warnings_from_the_mod()
    {
        var ours = World.BootDiagnostics
            .Where(d => d.Source == "orderairships" || d.Message.Contains("orderairships"))
            .Select(d => d.DescribeSource() + ": " + d.Message);
        Assert.Empty(ours);
    }

    [AtlasScenario]
    public void Every_item_file_is_registered()
    {
        var shipped = Api.Assets.GetMany("itemtypes/", "orderairships", loadAsset: false)
            .Select(a => a.Location.GetName()[..^".json".Length])
            .Order();
        var registered = Api.World.Items
            .Where(i => i.Code?.Domain == "orderairships")
            .Select(i => i.FirstCodePart())
            .Distinct()
            .Order();
        Assert.Equal(shipped, registered);
    }

    [AtlasScenario]
    public void Entities_use_the_mod_classes()
    {
        Assert.Equal("EntityFlyingMachine", Api.World.GetEntityType(new AssetLocation("orderairships:flyingmachine"))?.Class);
        Assert.Equal("EntityFlyingMachineConstruction",
            Api.World.GetEntityType(new AssetLocation("orderairships:flyingmachineconstruction"))?.Class);
        Assert.IsType<ItemFlyingMachineTrestles>(Api.World.GetItem(new AssetLocation("orderairships:trestles")));
        foreach (var t in EntityAirshipTiers)
        {
            Assert.Equal("EntityAirship", Api.World.GetEntityType(new AssetLocation($"orderairships:airship-{t}"))?.Class);
            Assert.Equal("EntityFlyingMachineConstruction", Api.World.GetEntityType(new AssetLocation($"orderairships:airship-{t}-site"))?.Class);
            Assert.IsType<ItemFlyingMachineTrestles>(Api.World.GetItem(new AssetLocation($"orderairships:skyframe-{t}")));
        }
        Assert.IsType<BlockMooringMast>(Api.World.GetBlock(new AssetLocation("orderairships:mooringmast")));
    }

    internal static readonly string[] EntityAirshipTiers = ["tetheredballoon", "balloon", "airship", "warship"];

    [AtlasScenario]
    public void Every_airship_site_stage_ingredient_resolves()
    {
        foreach (var t in EntityAirshipTiers)
        {
            var site = Api.World.GetEntityType(new AssetLocation($"orderairships:airship-{t}-site"));
            Assert.NotNull(site);
            var stages = site!.Attributes["stages"].AsArray();
            Assert.True(stages.Length >= 5, $"{t}: only {stages.Length} stages");
            foreach (var stage in stages)
            {
                foreach (var req in stage["requireStacks"].AsArray() ?? [])
                {
                    string code = req["code"].AsString();
                    if (code.Contains('*')) continue;
                    var loc = new AssetLocation(code);
                    bool found = req["type"].AsString() == "block" ? Api.World.GetBlock(loc) != null : Api.World.GetItem(loc) != null;
                    Assert.True(found, $"{t}: stage ingredient {code} does not exist");
                }
            }
        }
    }

    [AtlasScenario]
    public void Every_part_except_the_plane_itself_can_be_made()
    {
        var grid = Api.World.GridRecipes
            .Select(r => r.Output.ResolvedItemStack?.Collectible?.Code?.ToString());
        var smithing = Api.GetSmithingRecipes()
            .Select(r => r.Output.ResolvedItemStack?.Collectible?.Code?.ToString());
        var made = grid.Concat(smithing).Where(c => c != null).ToHashSet();

        // The plane and the airships are rolled out of their building sites, never crafted (the items are for creative)
        var parts = Api.World.Items
            .Where(i => i.Code?.Domain == "orderairships" && i.Code.Path != "flyingmachine" && !i.Code.Path.StartsWith("airship-"))
            .Select(i => i.Code.ToString());
        Assert.All(parts, code => Assert.Contains(code, made));
    }

    [AtlasScenario]
    public void Every_recipe_ingredient_resolves()
    {
        var ours = Api.World.GridRecipes
            .Where(r => r.Output.ResolvedItemStack?.Collectible?.Code?.Domain == "orderairships").ToList();
        Assert.NotEmpty(ours);
        Assert.All(ours, r => Assert.All(r.ResolvedIngredients.Where(i => i != null),
            i => Assert.True(i.Code.Path.Contains('*') || i.ResolvedItemStack != null, $"{r.Name}: {i.Code} did not resolve")));
    }

    [AtlasScenario]
    public void Every_item_and_entity_has_an_english_name()
    {
        var items = Api.World.Items.Where(i => i.Code?.Domain == "orderairships")
            .Select(i => "orderairships:item-" + i.Code.Path);
        var entities = new[] { "orderairships:item-creature-flyingmachine", "orderairships:item-creature-flyingmachineconstruction" }
            .Concat(EntityAirshipTiers.SelectMany(t => new[] { $"orderairships:item-creature-airship-{t}", $"orderairships:item-creature-airship-{t}-site" }));
        var blocks = new[] { "orderairships:block-mooringmast" };
        Assert.All(items.Concat(entities).Concat(blocks), key => Assert.True(Lang.HasTranslation(key), $"missing lang key {key}"));
    }
}
