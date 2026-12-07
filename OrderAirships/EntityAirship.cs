using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace OrderAirships;

/// <summary>
/// Lighter-than-air craft: tethered balloon, free balloon, small airship and war airship. One class, the tier is
/// entirely in the entity JSON (<c>attributes.airship</c>).
///
/// Flight model (deliberately simple and readable):
///   - A burner heats the envelope. Heat (0..1) follows the burner setting slowly, like a real hot-air balloon,
///     so the pilot has to think ahead. Burning uses fuel; with an empty burner the envelope cools.
///   - Lift = liftKg × heat × altitude factor (thinner air higher up). Load = empty mass + passengers + cargo.
///     More lift than load = climb, less = sink. The climb and sink rates are capped.
///   - Airborne craft drift with the wind (Vintage Story's wind always blows along +X; it is stronger higher up).
///   - Airships (attributes.airship.engine) have propellers: W/S = throttle, A/D = rudder. Balloons only turn slowly.
///   - Tethered balloons can't get further from their anchor than the tether is long.
///   - Any craft can be moored at a mooring mast (right-click the mast). A moored craft holds position.
///
/// Controls (pilot seat): Space = burner up, Ctrl = burner down (held at zero = vent hot air), W/S = throttle,
/// A/D = turn. Shift dismounts, but not high in the air unless moored.
///
/// NPC pilots press the same keys through the seat's controls (see <see cref="AirshipAutopilot"/>).
/// Nothing is free: they need fuel in the burner like anyone else.
/// </summary>
public class EntityAirship : EntityBoat, ISeatInstSupplier, IAircraft
{
    // ---- tuning (attributes.airship), these are the fallbacks
    double liftKg = 400;          // lift at full heat at sea level
    double emptyKg = 220;
    double passengerKg = 80;
    double cargoSlotKg = 12;      // per filled slot in an attached chest/crate
    double ceiling = 180;         // blocks above sea level where lift reaches zero
    double heatRise = 0.06;       // 1/s: how fast heat follows the burner upward
    double heatLoss = 0.012;      // per second, natural cooling toward the burner setting
    double ventRate = 0.08;       // per second extra cooling while venting
    double burnerRate = 0.35;     // burner setting change per second with Space/Ctrl held
    double maxClimb = 0.05;       // blocks per tick (×60 = blocks/s)
    double maxSink = 0.07;
    double climbGain = 4;         // 25% excess lift = full climb
    double verticalResponse = 0.9;
    double windDrift = 0.035;     // blocks/tick per unit of wind
    double horizontalResponse = 0.8;
    double groundFriction = 4;
    int safeDismountHeight = 3;

    // Fuel: seconds of full burn. Solid fuel is fed into the burner; its BurnDuration × fuelPerBurnSecond is added
    double fuelCapacitySeconds = 1800;
    double fuelPerBurnSecond = 4;
    int minFuelTemperature = 500;

    // Engines (airships only)
    bool hasEngine;
    double maxSpeed = 0.11;       // blocks per tick at full throttle in still air
    double thrustAccel = 0.02;
    double throttleRate = 0.4;
    double engineFuelRate = 0.6;  // fuel seconds per second at full throttle
    double turnRate = 0.35;       // rad/s at full rudder and speed
    double balloonTurnRate = 0.12;
    double turnResponse = 1.2;

    // Tether (tethered balloon)
    bool tethered;
    double tetherLength = 24;

    double mooringReach = 10;
    Vec3d burnerAt = new(0, 2.2, 0); // design frame: +X nose, +Y up, +Z right

    public const string BuiltOnSiteKey = EntityFlyingMachine.BuiltOnSiteKey;

    // ---- state
    public double Burner;   // pilot's setting 0..1
    public double Throttle; // 0..1
    double heat;
    bool venting;
    double syncAccum;

    public double Heat
    {
        get => heat;
        private set => heat = GameMath.Clamp(value, 0, 1);
    }

    public double FuelCapacitySeconds => fuelCapacitySeconds;
    public double FuelSeconds
    {
        get => WatchedAttributes.GetDouble("burnerFuel", 0);
        set => WatchedAttributes.SetDouble("burnerFuel", GameMath.Clamp(value, 0, fuelCapacitySeconds));
    }

    public bool HasEngine => hasEngine;
    public bool Tethered => tethered;
    public double TetherLength => tetherLength;
    public bool Venting => venting;
    public bool Airborne { get; private set; }

    public Vec3d? TetherAnchor
    {
        get => WatchedAttributes.HasAttribute("tetherX") ? new Vec3d(WatchedAttributes.GetDouble("tetherX"), WatchedAttributes.GetDouble("tetherY"), WatchedAttributes.GetDouble("tetherZ")) : null;
        set
        {
            if (value == null) { WatchedAttributes.RemoveAttribute("tetherX"); WatchedAttributes.RemoveAttribute("tetherY"); WatchedAttributes.RemoveAttribute("tetherZ"); return; }
            WatchedAttributes.SetDouble("tetherX", value.X); WatchedAttributes.SetDouble("tetherY", value.Y); WatchedAttributes.SetDouble("tetherZ", value.Z);
        }
    }

    /// <summary>The mast this craft is moored at, or null.</summary>
    public BlockPos? MooredAt
    {
        get => WatchedAttributes.HasAttribute("moorX") ? new BlockPos(WatchedAttributes.GetInt("moorX"), WatchedAttributes.GetInt("moorY"), WatchedAttributes.GetInt("moorZ")) : null;
        private set
        {
            if (value == null) { foreach (var k in new[] { "moorX", "moorY", "moorZ", "moorPX", "moorPY", "moorPZ" }) WatchedAttributes.RemoveAttribute(k); return; }
            WatchedAttributes.SetInt("moorX", value.X); WatchedAttributes.SetInt("moorY", value.Y); WatchedAttributes.SetInt("moorZ", value.Z);
        }
    }

    Vec3d? MooringPoint => WatchedAttributes.HasAttribute("moorPX") ? new Vec3d(WatchedAttributes.GetDouble("moorPX"), WatchedAttributes.GetDouble("moorPY"), WatchedAttributes.GetDouble("moorPZ")) : null;

    public override bool ApplyGravity => false;
    public override bool AllowOutsideLoadedRange => Api != null && Pos.Y >= Api.World.BlockAccessor.MapSizeY;
    public override double FrustumSphereRadius => base.FrustumSphereRadius * 6;

    SimpleParticleProperties? flame;
    double propAngle;

    public override void Initialize(EntityProperties properties, ICoreAPI api, long InChunkIndex3d)
    {
        base.Initialize(properties, api, InChunkIndex3d);
        heat = WatchedAttributes.GetDouble("heat", 0);
        Burner = WatchedAttributes.GetFloat("burner", 0);

        var a = properties.Attributes["airship"];
        if (!a.Exists) return;
        liftKg = a["liftKg"].AsDouble(liftKg);
        emptyKg = a["emptyKg"].AsDouble(emptyKg);
        passengerKg = a["passengerKg"].AsDouble(passengerKg);
        cargoSlotKg = a["cargoSlotKg"].AsDouble(cargoSlotKg);
        ceiling = a["ceiling"].AsDouble(ceiling);
        heatRise = a["heatRise"].AsDouble(heatRise);
        heatLoss = a["heatLoss"].AsDouble(heatLoss);
        ventRate = a["ventRate"].AsDouble(ventRate);
        burnerRate = a["burnerRate"].AsDouble(burnerRate);
        maxClimb = a["maxClimb"].AsDouble(maxClimb);
        maxSink = a["maxSink"].AsDouble(maxSink);
        climbGain = a["climbGain"].AsDouble(climbGain);
        verticalResponse = a["verticalResponse"].AsDouble(verticalResponse);
        windDrift = a["windDrift"].AsDouble(windDrift);
        horizontalResponse = a["horizontalResponse"].AsDouble(horizontalResponse);
        groundFriction = a["groundFriction"].AsDouble(groundFriction);
        safeDismountHeight = a["safeDismountHeight"].AsInt(safeDismountHeight);
        fuelCapacitySeconds = a["fuelCapacitySeconds"].AsDouble(fuelCapacitySeconds);
        fuelPerBurnSecond = a["fuelPerBurnSecond"].AsDouble(fuelPerBurnSecond);
        minFuelTemperature = a["minFuelTemperature"].AsInt(minFuelTemperature);
        balloonTurnRate = a["balloonTurnRate"].AsDouble(balloonTurnRate);
        turnResponse = a["turnResponse"].AsDouble(turnResponse);
        mooringReach = a["mooringReach"].AsDouble(mooringReach);
        var b = a["burnerAt"].AsArray<double>(null);
        if (b != null && b.Length == 3) burnerAt = new Vec3d(b[0], b[1], b[2]);

        var t = a["tether"];
        tethered = t.Exists;
        if (tethered) tetherLength = t["length"].AsDouble(tetherLength);

        var e = a["engine"];
        hasEngine = e.Exists;
        if (hasEngine)
        {
            maxSpeed = e["maxSpeed"].AsDouble(maxSpeed);
            thrustAccel = e["thrustAccel"].AsDouble(thrustAccel);
            throttleRate = e["throttleRate"].AsDouble(throttleRate);
            engineFuelRate = e["fuelRate"].AsDouble(engineFuelRate);
            turnRate = e["turnRate"].AsDouble(turnRate);
        }
    }

    /// <summary>New craft only. Spawned with the creative item they get a full burner; built on site they start empty.</summary>
    public override void OnEntitySpawn()
    {
        base.OnEntitySpawn();
        if (Api.Side != EnumAppSide.Server) return;
        if (!WatchedAttributes.GetBool(BuiltOnSiteKey)) FuelSeconds = fuelCapacitySeconds;
        if (tethered && TetherAnchor == null) TetherAnchor = Pos.XYZ;
    }

    // ------------------------------------------------------------------ load and lift

    public int PassengerCount()
    {
        int n = 0;
        var seatable = GetBehavior<EntityBehaviorSeatable>();
        if (seatable == null) return 0;
        foreach (var seat in seatable.Seats) if (seat.Passenger != null) n++;
        return n;
    }

    public int CargoSlotsFilled()
    {
        var inv = GetBehavior<EntityBehaviorRideableAccessories>()?.Inventory;
        if (inv == null) return 0;
        int n = 0;
        foreach (var slot in inv)
        {
            if (slot.Empty) continue;
            n++;
            // A chest or crate on board: count what's inside it too
            var contents = slot.Itemstack.Attributes?.GetTreeAttribute("contents");
            if (contents != null) n += contents.Count;
        }
        return n;
    }

    public double LoadKg => emptyKg + PassengerCount() * passengerKg + CargoSlotsFilled() * cargoSlotKg;

    double AltitudeFactor(double y) => GameMath.Clamp(1 - (y - World.SeaLevel) / ceiling, 0, 1);

    /// <summary>Lift at the current heat and height, in kg.</summary>
    public double LiftKg => liftKg * Heat * AltitudeFactor(Pos.Y);

    /// <summary>Lift needed to hover at this height, as a fraction of the envelope's full heat. Above 1 = can't.</summary>
    public double HeatToHover => liftKg <= 0 ? 99 : LoadKg / (liftKg * Math.Max(0.001, AltitudeFactor(Pos.Y)));

    /// <summary>Highest altitude (blocks above sea level) this craft can hold at full heat with its current load.</summary>
    public double CeilingWithLoad => Math.Max(0, ceiling * (1 - LoadKg / liftKg));

    // ------------------------------------------------------------------ fuel

    /// <summary>True when this item can feed the burner.</summary>
    public bool IsBurnerFuel(ItemStack? stack)
    {
        var props = stack?.Collectible?.CombustibleProps;
        return props != null && props.BurnDuration > 0 && props.BurnTemperature >= minFuelTemperature && props.SmeltedStack == null;
    }

    /// <summary>
    /// Feeds up to <paramref name="max"/> items from the slot into the burner, as long as there is room. Server only.
    /// Returns how many were used. NPC crews call this too: it is the same act as a player's right-click.
    /// </summary>
    public int TryAddFuel(ItemSlot slot, int max = 1)
    {
        if (Api.Side != EnumAppSide.Server || slot?.Itemstack == null || !IsBurnerFuel(slot.Itemstack)) return 0;
        double per = slot.Itemstack.Collectible.CombustibleProps.BurnDuration * fuelPerBurnSecond;
        int used = 0;
        while (used < max && !slot.Empty && FuelSeconds + per <= fuelCapacitySeconds + per * 0.5)
        {
            FuelSeconds += per;
            slot.TakeOut(1);
            used++;
        }
        if (used > 0) slot.MarkDirty();
        return used;
    }

    // ------------------------------------------------------------------ mooring

    /// <summary>Moors at the mast at <paramref name="mast"/> if it is within reach. Server only. Returns a lang key on failure.</summary>
    public string? TryMoor(BlockPos mast)
    {
        if (World.BlockAccessor.GetBlock(mast) is not BlockMooringMast) return "orderairships:moor-nomast";
        if (mast.ToVec3d().Add(0.5, 0.5, 0.5).DistanceTo(Pos.XYZ) > mooringReach) return "orderairships:moor-toofar";
        MooredAt = mast.Copy();
        WatchedAttributes.SetDouble("moorPX", Pos.X);
        WatchedAttributes.SetDouble("moorPY", Pos.Y);
        WatchedAttributes.SetDouble("moorPZ", Pos.Z);
        return null;
    }

    public void Unmoor() => MooredAt = null;

    /// <summary>The airship nearest to <paramref name="pos"/> within <paramref name="range"/>, or null.</summary>
    public static EntityAirship? Nearest(IWorldAccessor world, Vec3d pos, double range)
    {
        EntityAirship? best = null;
        double bestDist = double.MaxValue;
        foreach (var e in world.GetEntitiesAround(pos, (float)range, (float)range, en => en is EntityAirship))
        {
            double d = e.Pos.DistanceTo(pos);
            if (d < bestDist) { bestDist = d; best = (EntityAirship)e; }
        }
        return best;
    }

    // ------------------------------------------------------------------ ticking

    public override void OnGameTick(float dt)
    {
        base.OnGameTick(dt);
        if (Api.Side != EnumAppSide.Server) return;
        NpcPilotPhysics.Update(this, ref seatSupplier);

        if (MooredAt is BlockPos mast && World.BlockAccessor.GetBlock(mast) is not BlockMooringMast) Unmoor(); // mast broken

        syncAccum += dt;
        if (syncAccum >= 0.5)
        {
            syncAccum = 0;
            if (Math.Abs(WatchedAttributes.GetDouble("heat") - heat) > 0.005) WatchedAttributes.SetDouble("heat", heat);
            if (Math.Abs(WatchedAttributes.GetFloat("burner") - Burner) > 0.01) WatchedAttributes.SetFloat("burner", (float)Burner);
            if (Math.Abs(WatchedAttributes.GetFloat("throttle") - Throttle) > 0.01) WatchedAttributes.SetFloat("throttle", (float)Throttle);
            if (WatchedAttributes.GetBool("venting") != venting) WatchedAttributes.SetBool("venting", venting);
        }
    }

    EntityControls? PilotControls()
    {
        var seatable = GetBehavior<EntityBehaviorSeatable>();
        if (seatable?.Controller == null) return null;
        foreach (var seat in seatable.Seats)
        {
            if (seat.Passenger == seatable.Controller) return seat.Controls;
        }
        return null;
    }

    bool IsPilot(EntityAgent? viewer) => viewer?.MountedOn is IMountableSeat seat && seat.Entity == this && seat.CanControl;

    /// <summary>Burner as everyone sees it: the pilot's own value for the pilot, else synced from the server.</summary>
    public double BurnerSeenBy(EntityAgent? viewer) => IsPilot(viewer) || Api.Side == EnumAppSide.Server ? Burner : WatchedAttributes.GetFloat("burner", 0);
    public double HeatSeenBy(EntityAgent? viewer) => IsPilot(viewer) || Api.Side == EnumAppSide.Server ? Heat : WatchedAttributes.GetDouble("heat", 0);
    public double ThrottleSeenBy(EntityAgent? viewer) => IsPilot(viewer) || Api.Side == EnumAppSide.Server ? Throttle : WatchedAttributes.GetFloat("throttle", 0);

    bool OnGroundProbe()
    {
        var box = CollisionBox;
        if (box == null) return OnGround;
        groundProbe.Set(box.X1, box.Y1 - 0.08f, box.Z1, box.X2, box.Y1, box.Z2);
        return World.CollisionTester.IsColliding(World.BlockAccessor, groundProbe, Pos.XYZ, false);
    }
    readonly Cuboidf groundProbe = new();

    double WindSpeedAt(Vec3d pos)
    {
        if (Api is ICoreClientAPI) return GlobalConstants.CurrentWindSpeedClient.X;
        windCheck -= 1;
        if (windCheck <= 0)
        {
            windCheck = 60;
            var weather = Api.ModLoader.GetModSystem<WeatherSystemBase>();
            cachedWind = weather?.WeatherDataSlowAccess?.GetWindSpeed(pos) ?? 0;
        }
        return cachedWind;
    }
    double cachedWind;
    IMountable? seatSupplier;
    int windCheck;

    protected override void updateBoatAngleAndMotion(float dt)
    {
        dt = Math.Min(0.5f, dt);
        SeatsToMotion(GlobalConstants.PhysicsFrameTime);
        var controls = PilotControls();
        var pos = Pos;
        bool server = Api.Side == EnumAppSide.Server;

        // --- pilot input
        venting = false;
        int steer = 0;
        if (controls != null)
        {
            if (controls.Jump) Burner += burnerRate * dt;
            if (controls.Sprint)
            {
                if (Burner <= 0.001) venting = true;
                Burner -= burnerRate * dt;
            }
            if (hasEngine)
            {
                if (controls.Forward) Throttle += throttleRate * dt;
                if (controls.Backward) Throttle -= throttleRate * dt;
            }
            steer = (controls.Left ? 1 : 0) - (controls.Right ? 1 : 0);
        }
        else
        {
            // Nobody at the controls: burner and engines go out. A moored craft keeps whatever heat it has
            Burner = 0;
            Throttle = 0;
        }
        Burner = GameMath.Clamp(Burner, 0, 1);
        Throttle = GameMath.Clamp(Throttle, 0, 1);

        // --- fuel (server owns the number, clients read it)
        double fuel = FuelSeconds;
        if (fuel <= 0) { Burner = 0; Throttle = 0; }
        else if (server)
        {
            double burn = Burner + Throttle * engineFuelRate;
            if (burn > 0) FuelSeconds = fuel - burn * dt;
        }

        // --- envelope heat follows the burner slowly
        if (Burner > Heat) Heat += (Burner - Heat) * heatRise * dt + 0.0001;
        else Heat -= Math.Min(Heat - Burner, heatLoss * dt);
        if (venting) Heat -= ventRate * dt;

        bool grounded = OnGroundProbe();
        var moorPoint = MooredAt != null ? MooringPoint : null;

        // --- vertical
        double load = LoadKg;
        double excess = load > 0 ? (LiftKg - load) / load : 0;
        double targetVy = GameMath.Clamp(excess * climbGain, -1, 1);
        targetVy *= targetVy > 0 ? maxClimb : maxSink;
        if (moorPoint != null) targetVy = GameMath.Clamp((moorPoint.Y - pos.Y) * 0.5, -maxSink, maxClimb);
        if (grounded && targetVy < 0) targetVy = -0.01; // rest on the ground
        pos.Motion.Y += (targetVy - pos.Motion.Y) * Math.Min(1, verticalResponse * dt);
        Airborne = !grounded || pos.Motion.Y > 0.002;

        // --- horizontal: engines, wind, ground friction
        if (hasEngine)
        {
            double drag = maxSpeed > 0 ? thrustAccel / (maxSpeed * maxSpeed) : 0;
            ForwardSpeed += (Throttle * thrustAccel - drag * ForwardSpeed * ForwardSpeed) * dt;
            if (grounded) ForwardSpeed -= Math.Min(ForwardSpeed, 0.05 * dt);
            ForwardSpeed = Math.Max(0, ForwardSpeed);
        }
        else ForwardSpeed = 0;

        var forward = pos.GetViewVector().Mul(-1f);
        double fx = forward.X, fz = forward.Z, flen = Math.Sqrt(fx * fx + fz * fz);
        if (flen > 1e-6) { fx /= flen; fz /= flen; }

        double tvx = fx * ForwardSpeed, tvz = fz * ForwardSpeed;
        if (Airborne && moorPoint == null) tvx += WindSpeedAt(pos.XYZ) * windDrift; // VS wind blows along +X

        double response = grounded ? groundFriction : horizontalResponse;
        if (moorPoint != null)
        {
            tvx = GameMath.Clamp((moorPoint.X - pos.X) * 0.5, -0.05, 0.05);
            tvz = GameMath.Clamp((moorPoint.Z - pos.Z) * 0.5, -0.05, 0.05);
            response = 2;
        }
        pos.Motion.X += (tvx - pos.Motion.X) * Math.Min(1, response * dt);
        pos.Motion.Z += (tvz - pos.Motion.Z) * Math.Min(1, response * dt);

        // --- tether: never further from the anchor than the rope is long
        if (tethered && TetherAnchor is Vec3d anchor)
        {
            double nx = pos.X + pos.Motion.X - anchor.X, ny = pos.Y + pos.Motion.Y - anchor.Y, nz = pos.Z + pos.Motion.Z - anchor.Z;
            double dist = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (dist > tetherLength)
            {
                double k = tetherLength / dist;
                pos.Motion.X = anchor.X + nx * k - pos.X;
                pos.Motion.Y = Math.Min(pos.Motion.Y, anchor.Y + ny * k - pos.Y);
                pos.Motion.Z = anchor.Z + nz * k - pos.Z;
            }
        }

        // --- turning: rudder works with airspeed; balloons can only swing the basket around slowly
        double targetTurn;
        if (hasEngine) targetTurn = steer * turnRate * Math.Max(0.3, Math.Min(1, ForwardSpeed / Math.Max(0.001, maxSpeed * 0.5)));
        else targetTurn = steer * balloonTurnRate;
        if (grounded && !hasEngine) targetTurn = 0;
        double targetAv = targetTurn / 30.0; // vanilla units: yaw per tick / 30
        AngularVelocity += (targetAv - AngularVelocity) * Math.Min(1, turnResponse * dt);

        var physics = GetBehavior<EntityBehaviorPassivePhysicsMultiBox>();
        if (physics != null && AngularVelocity != 0.0)
        {
            float yawDelta = (float)AngularVelocity * dt * 30f;
            if (physics.AdjustCollisionBoxesToYaw(dt, true, pos.Yaw + yawDelta)) pos.Yaw += yawDelta;
            else AngularVelocity = 0;
        }
        else physics?.AdjustCollisionBoxesToYaw(dt, true, pos.Yaw);
        pos.Roll = 0f;
    }

    // ------------------------------------------------------------------ interaction

    public bool IsAboard(EntityAgent entity) => entity.MountedOn?.Entity == this;

    public override void OnInteract(EntityAgent byEntity, ItemSlot itemslot, Vec3d hitPosition, EnumInteractMode mode)
    {
        // Disassembly: Shift + wrench, held (same as the plane)
        if (mode == EnumInteractMode.Interact && byEntity.Controls.ShiftKey && !IsAboard(byEntity)
            && FlyingMachineMaterials.IsDisassemblyTool(itemslot?.Itemstack, Properties.Attributes))
        {
            if (Api is ICoreClientAPI capi0 && byEntity == capi0.World.Player.Entity)
            {
                string? error = DisassembleError(byEntity);
                if (error != null) FlyingMachineMaterials.Error(this, byEntity, error);
                else FlyingMachineHoldAction.Start(capi0, this, Properties.Attributes,
                    () => capi0.Network.SendEntityPacket(EntityId, PacketDisassemble, null));
            }
            return;
        }

        // Feed the burner: right-click with fuel. Shift feeds the whole stack (as much as fits)
        if (mode == EnumInteractMode.Interact && IsBurnerFuel(itemslot?.Itemstack))
        {
            if (Api.Side == EnumAppSide.Server)
            {
                int used = TryAddFuel(itemslot!, byEntity.Controls.ShiftKey ? 64 : 1);
                if (used == 0 && byEntity is EntityPlayer ep && ep.Player is IServerPlayer sp)
                {
                    sp.SendIngameError("orderairships-burnerfull", Lang.Get("orderairships:burner-full"));
                }
            }
            return;
        }

        // Creative shortcut: Shift + empty hand picks the craft up
        if (mode == EnumInteractMode.Interact && byEntity.Controls.ShiftKey && itemslot?.Empty != false
            && (byEntity as EntityPlayer)?.Player?.WorldData.CurrentGameMode == EnumGameMode.Creative
            && DisassembleError(byEntity) == null)
        {
            if (World.Side == EnumAppSide.Server)
            {
                var item = World.GetItem(Code);
                if (item != null)
                {
                    var stack = new ItemStack(item);
                    if (!byEntity.TryGiveItemStack(stack)) World.SpawnItemEntity(stack, Pos.XYZ);
                }
                Die(EnumDespawnReason.Removed);
            }
            return;
        }
        base.OnInteract(byEntity, itemslot, hitPosition, mode);
    }

    const int PacketDisassemble = 1002;

    string? DisassembleError(EntityAgent? byEntity)
    {
        if (byEntity != null && FlyingMachineMaterials.OwnerError(this, byEntity) is string owner) return owner;
        if (GetBehavior<EntityBehaviorSeatable>()?.AnyMounted() == true) return "orderairships:disassemble-occupied";
        if (GetBehavior<EntityBehaviorRideableAccessories>()?.Inventory.Empty == false) return "orderairships:disassemble-cargo";
        if (!OnGroundProbe() || Pos.Motion.Length() > 0.02) return "orderairships:airship-notlanded";
        return null;
    }

    public override void OnReceivedClientPacket(IServerPlayer player, int packetid, byte[] data)
    {
        base.OnReceivedClientPacket(player, packetid, data);
        if (packetid != PacketDisassemble) return;
        if (!Alive || player.Entity.Pos.DistanceTo(Pos) >= 10 || DisassembleError(player.Entity) != null) return;
        if (!FlyingMachineMaterials.IsDisassemblyTool(player.InventoryManager.ActiveHotbarSlot?.Itemstack, Properties.Attributes)) return;

        string siteCode = Properties.Attributes["constructionEntity"].AsString();
        var stacks = FlyingMachineMaterials.Stored(this) ?? (siteCode != null ? FlyingMachineMaterials.FromStages(World, siteCode) : new List<ItemStack>());
        var siteType = siteCode != null ? World.GetEntityType(new AssetLocation(siteCode)) : null;
        string? frameCode = siteType?.Attributes?["returnsItem"].AsString();
        if (frameCode != null && World.GetItem(new AssetLocation(frameCode)) is Item frame) stacks.Add(new ItemStack(frame));
        FlyingMachineMaterials.GiveBack(player.Entity, stacks, Pos.XYZ);
        World.Logger.Audit("{0} took apart an airship ({1}) at {2}.", player.PlayerName, Code, Pos);
        Die(EnumDespawnReason.Removed);
    }

    public new IMountableSeat CreateSeat(IMountable mountable, string seatId, SeatConfig config = null!)
    {
        return new EntityFlyingMachineSeat(mountable, seatId, config);
    }

    public bool DismountBlocked()
    {
        if (MooredAt != null || OnGroundProbe()) return false;
        var ba = World.BlockAccessor;
        var bp = Pos.AsBlockPos;
        for (int i = 0; i <= safeDismountHeight; i++, bp.Y--)
        {
            if (ba.GetBlock(bp, BlockLayersAccess.Fluid).IsLiquid()) return false;
            var boxes = ba.GetBlock(bp).GetCollisionBoxes(ba, bp);
            if (boxes != null && boxes.Length > 0) return false;
        }
        return true;
    }

    public override string GetInfoText()
    {
        // Drop the vanilla selection-box line (its lang key never resolves for modded entities, see EntityFlyingMachine)
        var lines = new List<string>(base.GetInfoText().Split('\n'));
        lines.RemoveAll(l => l.Contains("-selectionbox-"));
        var sb = new System.Text.StringBuilder(string.Join("\n", lines));
        sb.AppendLine();
        sb.AppendLine(Lang.Get("orderairships:info-fuel", Math.Round(FuelSeconds / 60.0, 1), Math.Round(fuelCapacitySeconds / 60.0)));
        sb.AppendLine(Lang.Get("orderairships:info-load", Math.Round(LoadKg), Math.Round(liftKg)));
        if (MooredAt != null) sb.AppendLine(Lang.Get("orderairships:info-moored"));
        if (tethered) sb.AppendLine(Lang.Get("orderairships:info-tether", tetherLength));
        string? owner = WatchedAttributes.GetString(FlyingMachineMaterials.OwnerNameKey);
        if (!string.IsNullOrEmpty(owner)) sb.AppendLine(Lang.Get("orderairships:site-owner", owner));
        return sb.ToString().TrimEnd();
    }

    public override WorldInteraction[] GetInteractionHelp(IClientWorldAccessor world, EntitySelection es, IClientPlayer player)
    {
        var help = base.GetInteractionHelp(world, es, player) ?? Array.Empty<WorldInteraction>();
        fuelHelp ??= new[]
        {
            new WorldInteraction
            {
                ActionLangCode = "orderairships:burner-feed",
                MouseButton = EnumMouseButton.Right,
                Itemstacks = FuelStacks(world)
            },
            new WorldInteraction
            {
                ActionLangCode = "orderairships:disassemble",
                HotKeyCode = "shift",
                MouseButton = EnumMouseButton.Right,
                Itemstacks = FlyingMachineMaterials.ToolStacks(world, Properties.Attributes)
            }
        };
        return help.Append(fuelHelp);
    }
    static WorldInteraction[]? fuelHelp;

    ItemStack[] FuelStacks(IWorldAccessor world)
    {
        var list = new List<ItemStack>();
        foreach (var code in new[] { "game:charcoal", "game:coke", "game:ore-bituminouscoal", "game:firewood" })
        {
            var item = world.GetItem(new AssetLocation(code));
            if (item != null && IsBurnerFuel(new ItemStack(item))) list.Add(new ItemStack(item));
        }
        return list.ToArray();
    }

    // ------------------------------------------------------------------ client visuals

    public override void OnRenderFrame(float dt, EnumRenderStage stage)
    {
        base.OnRenderFrame(dt, stage);
        if (Api is not ICoreClientAPI capi || capi.IsGamePaused) return;
        if (Properties.Client.Renderer is not EntityShapeRenderer renderer) return;

        // Gentle sway in the air, a lean into turns, a little nose-down under power
        double t = capi.InWorldEllapsedMilliseconds / 1000.0;
        float sway = Airborne ? (float)(Math.Sin(t * 0.7) * 0.02 + Math.Sin(t * 1.3) * 0.01) : 0;
        renderer.xangle = sway + (float)AngularVelocity * 6f;
        renderer.yangle = 0;
        renderer.zangle = (float)(Math.Cos(t * 0.5) * 0.01) - (float)ThrottleSeenBy(capi.World.Player?.Entity) * 0.03f;

        if (hasEngine && AnimManager?.Animator != null)
        {
            double th = ThrottleSeenBy(capi.World.Player?.Entity);
            propAngle = GameMath.Mod(propAngle + th * 5 * 360 * dt, 360);
            if (!AnimManager.IsAnimationActive("propspin")) AnimManager.StartAnimation("propspin");
            var state = AnimManager.GetAnimationState("propspin");
            if (state != null)
            {
                state.CurrentFrame = (float)(propAngle / 360 * 30);
                state.BlendedWeight = 1;
                state.EasingFactor = 1;
            }
        }
    }

    public override void OnAsyncParticleTick(float dt, IAsyncParticleManager manager)
    {
        // No water splashes from the boat class. A burner flame instead, bigger with the burner open
        var viewer = (Api as ICoreClientAPI)?.World.Player?.Entity;
        double burner = BurnerSeenBy(viewer);
        if (burner <= 0.01) return;

        flame ??= new SimpleParticleProperties(
            1, 1, ColorUtil.ToRgba(255, 255, 180, 60), new Vec3d(), new Vec3d(0.15, 0.1, 0.15),
            new Vec3f(-0.05f, 0.6f, -0.05f), new Vec3f(0.05f, 1.4f, 0.05f), 0.35f, -0.05f, 0.3f, 0.6f, EnumParticleModel.Quad)
        {
            VertexFlags = 128,
            SelfPropelled = true,
            OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -200),
            SizeEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -0.4f)
        };

        var view = Pos.GetViewVector();
        double fx = -view.X, fz = -view.Z, len = Math.Sqrt(fx * fx + fz * fz);
        if (len < 1e-6) return;
        fx /= len; fz /= len;
        double rx = -fz, rz = fx;
        float qty = (float)(1 + 4 * burner);
        flame.MinQuantity = qty;
        flame.AddQuantity = qty;
        flame.MinPos.Set(Pos.X + fx * burnerAt.X + rx * burnerAt.Z - 0.07, Pos.Y + burnerAt.Y, Pos.Z + fz * burnerAt.X + rz * burnerAt.Z - 0.07);
        flame.MinVelocity.Set((float)Pos.Motion.X * 20 - 0.05f, 0.6f + (float)burner, (float)Pos.Motion.Z * 20 - 0.05f);
        manager.Spawn(flame);
    }
}
