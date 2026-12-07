using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.GameContent;

namespace OrderAirships;

/// <summary>
/// Vanilla physics skips a vehicle on the server while someone sits in a controlling seat, because a player's client
/// moves it and sends the position. An NPC pilot has no client, so the vehicle would freeze in place. While an NPC
/// holds the controls we hide the seat supplier from the physics behaviour so the server moves the craft itself.
/// Call every server tick.
/// </summary>
public static class NpcPilotPhysics
{
    public static void Update(Entity vehicle, ref IMountable? original)
    {
        var physics = vehicle.GetBehavior<EntityBehaviorPassivePhysicsMultiBox>();
        if (physics == null) return;
        original ??= physics.mountableSupplier;
        var controller = vehicle.GetBehavior<EntityBehaviorSeatable>()?.Controller;
        bool npcFlown = controller != null && controller is not EntityPlayer;
        var want = npcFlown ? null : original;
        if (physics.mountableSupplier != want) physics.mountableSupplier = want;
    }
}
