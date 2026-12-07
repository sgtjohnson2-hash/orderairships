using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace OrderAirships;

/// <summary>
/// Mooring mast. Right-click it to moor the nearest airship or balloon within reach (it then holds its position,
/// and the crew can step off at any height), right-click again to cast off. Break the mast and the craft is free.
/// Works from the ground or from aboard.
/// </summary>
public class BlockMooringMast : Block
{
    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
    {
        if (world.Side != EnumAppSide.Server) return true;
        double reach = Attributes?["reach"].AsDouble(10) ?? 10;
        var center = blockSel.Position.ToVec3d().Add(0.5, 0.5, 0.5);
        var ship = EntityAirship.Nearest(world, center, reach);
        var sp = byPlayer as IServerPlayer;
        if (ship == null)
        {
            sp?.SendIngameError("orderairships-moor", Lang.GetL(sp.LanguageCode, "orderairships:moor-noship"));
            return true;
        }
        if (ship.MooredAt is BlockPos at && at.Equals(blockSel.Position))
        {
            ship.Unmoor();
            sp?.SendMessage(GlobalConstants.InfoLogChatGroup, Lang.GetL(sp.LanguageCode, "orderairships:moor-castoff"), EnumChatType.Notification);
            return true;
        }
        string? error = ship.TryMoor(blockSel.Position);
        if (error != null) sp?.SendIngameError("orderairships-moor", Lang.GetL(sp.LanguageCode, error));
        else sp?.SendMessage(GlobalConstants.InfoLogChatGroup, Lang.GetL(sp.LanguageCode, "orderairships:moor-done"), EnumChatType.Notification);
        return true;
    }

    public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
    {
        return new[] { new WorldInteraction { ActionLangCode = "orderairships:moor-help", MouseButton = EnumMouseButton.Right } };
    }
}
