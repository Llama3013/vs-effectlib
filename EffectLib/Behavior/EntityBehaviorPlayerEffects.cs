using System;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;

#pragma warning disable IDE0130
namespace EffectLib
#pragma warning restore IDE0130
{
    public class EntityBehaviorPlayerEffects : EntityBehavior
    {
        private const int CarryPollMs = 250;

        private readonly EntityPlayer player;

        private bool carryPending;
        private long carryChangedMs;
        private long lastDrainMs;

        private IInventory hookedHotbar;
        private IInventory hookedBackpack;
        private IInventory hookedWorn;

        private long pollListenerId;
        private long safetyNetListenerId;
        private long durabilityListenerId;

        public EntityBehaviorPlayerEffects(Entity entity)
            : base(entity)
        {
            if (entity is EntityPlayer ep && entity.World.Side == EnumAppSide.Server)
            {
                player = ep;
                Manager = new EffectManager(ep);

                // A class or trait change - from character selection, a command or another mod -
                // re-checks class- and trait-limited effects. See EffectRequirements.
                ep.WatchedAttributes.RegisterModifiedListener(EffectRequirements.ClassAttr, OnCharacterChanged);
                ep.WatchedAttributes.RegisterModifiedListener(EffectRequirements.ExtraTraitsAttr, OnCharacterChanged);
            }
        }

        private void OnCharacterChanged()
        {
            Manager.RemoveDisallowed();
            MarkCarryDirty();
        }

        public EffectManager Manager { get; private set; }

        public override string PropertyName() => "effectlibPlayerEffects";

        public override void OnEntityDespawn(EntityDespawnData despawnData)
        {
            base.OnEntityDespawn(despawnData);
            StopCarryTracking();
        }

        public override void OnEntityRevive()
        {
            base.OnEntityRevive();
            Manager?.OnRevived();
        }

        // Call once the player is actually playing, so their inventories exist.
        public void StartCarryTracking()
        {
            IPlayerInventoryManager inventoryManager = player?.Player?.InventoryManager;
            if (Manager == null || inventoryManager == null || !CollectibleBehaviorEffectCarry.AnyLoaded)
                return;

            StopCarryTracking();

            hookedHotbar = inventoryManager.GetHotbarInventory();
            hookedBackpack = inventoryManager.GetOwnInventory(GlobalConstants.backpackInvClassName);
            hookedWorn = inventoryManager.GetOwnInventory(GlobalConstants.characterInvClassName);

            foreach (IInventory inventory in new[] { hookedHotbar, hookedBackpack, hookedWorn })
                if (inventory != null)
                    inventory.SlotModified += OnCarrySlotModified;

            IWorldAccessor world = entity.World;
            pollListenerId = world.RegisterGameTickListener(OnCarryPollTick, CarryPollMs);
            safetyNetListenerId = world.RegisterGameTickListener(
                _ => RunCarryScan(),
                (int)(EffectLibConfig.Loaded.CarrySafetyNetIntervalSec * 1000)
            );
            durabilityListenerId = world.RegisterGameTickListener(
                OnDurabilityTick,
                (int)(EffectLibConfig.Loaded.CarryDurabilityCheckIntervalSec * 1000)
            );
            lastDrainMs = world.ElapsedMilliseconds;

            MarkCarryDirty();
        }

        public void StopCarryTracking()
        {
            foreach (IInventory inventory in new[] { hookedHotbar, hookedBackpack, hookedWorn })
                if (inventory != null)
                    inventory.SlotModified -= OnCarrySlotModified;

            hookedHotbar = null;
            hookedBackpack = null;
            hookedWorn = null;

            foreach (long listenerId in new[] { pollListenerId, safetyNetListenerId, durabilityListenerId })
                if (listenerId != 0)
                    entity.World.UnregisterGameTickListener(listenerId);

            pollListenerId = safetyNetListenerId = durabilityListenerId = 0;
        }

        // Removes carry effects without saving them - the next scan after rejoining re-derives
        // them from whatever the player is carrying then.
        public void SuspendCarryEffects()
        {
            StopCarryTracking();

            if (Manager == null)
                return;

            foreach (string id in Manager.ActiveIds.Where(CarryEffectIds.Is).ToList())
                Manager.RemoveEffect(id, notify: false);
        }

        // Scans are deferred until nothing has changed for CarryScanDelaySec, so scrolling
        // through the hotbar only settles on the slot the player stops on.
        public void MarkCarryDirty()
        {
            carryPending = true;
            carryChangedMs = entity.World.ElapsedMilliseconds;
        }

        private void OnCarryPollTick(float dt)
        {
            if (
                carryPending
                && entity.World.ElapsedMilliseconds - carryChangedMs
                    >= EffectLibConfig.Loaded.CarryScanDelaySec * 1000
            )
                RunCarryScan();
        }

        private void RunCarryScan()
        {
            // Cleared after, not before - the scan's own apply/remove calls mark dirty again, and a
            // scan that couldn't run (e.g. player dead) stays pending until it can.
            if (CarryEffectScanner.Scan(player, Manager))
                carryPending = false;
        }

        private void OnDurabilityTick(float dt)
        {
            long now = entity.World.ElapsedMilliseconds;
            float intervalSec = EffectLibConfig.Loaded.CarryDurabilityCheckIntervalSec;

            // Real elapsed time so lag doesn't cause problems
            float elapsedSec = Math.Min((now - lastDrainMs) / 1000f, intervalSec * 2);
            lastDrainMs = now;

            if (CarryEffectScanner.DrainDurability(player, Manager, elapsedSec))
                RunCarryScan();
        }

        private void OnCarrySlotModified(int slotId) => MarkCarryDirty();

        public static EffectManager ManagerFor(EntityPlayer entity)
        {
            if (entity?.Properties == null)
                return null;

            if (!entity.HasBehavior<EntityBehaviorPlayerEffects>())
                entity.AddBehavior(new EntityBehaviorPlayerEffects(entity));

            return entity.GetBehavior<EntityBehaviorPlayerEffects>()?.Manager;
        }
    }
}
