using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace EffectLib
{
    public sealed class AppliedEffect(string effectId, EffectContext ctx)
    {
        private const string MaxHealthStat = "maxhealthExtraPoints";

        public readonly string EffectId = effectId;
        public readonly EffectContext Context = ctx;

        // The code an effect's modifiers are stored under in entity.Stats.
        public static string StatCode(string effectId) => "effectlib-" + effectId;

        private string OwnStatCode => StatCode(EffectId);

        private const string FallFactorStat = "fallDamageFactor";

        internal static void SetFall(EntityAgent entity, EffectContext ctx, string statCode, bool on)
        {
            if (!(ctx.NoFallDamage || ctx.FallDamageReduction > 0f) || ctx.Duration == 0)
                return;

            if (!on)
                entity.Stats.Remove(FallFactorStat, statCode + "-fall");
            else if (EffectPolicy.IsAllowed(EffectCapability.Fall))
                entity.Stats.Set(
                    FallFactorStat,
                    statCode + "-fall",
                    ctx.NoFallDamage ? -1f : -Math.Min(ctx.FallDamageReduction, 1f),
                    false
                );
        }

        private bool TicksHealth => Context.TickSec > 0 && Math.Abs(Context.Health) > float.Epsilon;

        // Timed ticking health uses vanilla damage-over-time, which runs on real time. Endless and
        // calendar effects are ticked by EffectManager's listener instead, and so are conditional
        // ones, so going dormant only has to skip ticks.
        private bool UsesVanillaDamageOverTime =>
            TicksHealth && !Context.IsEndless && !Context.IsCalendar && !Context.HasConditions;

        // Tags this effect's vanilla damage-over-time so it can be stopped if the effect ends early.
        // Negative, so it never matches vanilla's own EnumDamageOverTimeEffectType values.
        // This is probably over engineered but this allows multiple effects to tick health at once without interfering with each other, and
        // also allows the same effect to be applied multiple times without overwriting the previous one.
        private int DamageOverTimeType
        {
            get
            {
                uint hash = 2166136261;
                foreach (char c in EffectId)
                    hash = (hash ^ c) * 16777619;
                return (int)(hash | 0x80000000);
            }
        }

        // A dormant effect (its conditions failing) starts without its stats.
        public void Apply(EntityPlayer entity, bool resume = false, bool instantHealth = true, bool dormant = false)
        {
            if (!dormant)
                ApplyStats(entity);

            // Vanilla damage-over-time survives a resume by itself, and other ticking health is
            // driven by EffectManager's tick listener instead.
            if (resume || (TicksHealth && !UsesVanillaDamageOverTime))
                return;

            if (UsesVanillaDamageOverTime)
                ApplyTimedHealth(entity, Context.Duration);
            else if (instantHealth)
                ApplyHealth(entity);
        }

        // Heals get through ReceiveDamage on a dead player, so an effect kept through death waits.
        public void ApplyHealthTick(EntityPlayer entity)
        {
            if (entity.Alive)
                ApplyHealth(entity);
        }

        // Restarts vanilla damage-over-time for the time left, after death has cleared it.
        public void ResumeTimedHealth(EntityPlayer entity, int remainingSec)
        {
            if (!UsesVanillaDamageOverTime || remainingSec <= 0)
                return;

            entity.GetBehavior<EntityBehaviorHealth>()?.StopDoTEffect(DamageOverTimeType);
            ApplyTimedHealth(entity, remainingSec);
        }

        // stopDamageOverTime is false at natural expiry, so the last vanilla ticks still land.
        public void Remove(EntityPlayer entity, bool stopDamageOverTime = true)
        {
            RemoveStats(entity);

            if (stopDamageOverTime && UsesVanillaDamageOverTime)
                entity.GetBehavior<EntityBehaviorHealth>()?.StopDoTEffect(DamageOverTimeType);
        }

        // Stats are all a dormant effect has to drop - EffectManager skips its ticks and flags.
        public void SetDormant(EntityPlayer entity, bool dormant)
        {
            if (dormant)
                RemoveStats(entity);
            else
                ApplyStats(entity);
        }

        private void ApplyStats(EntityPlayer entity)
        {
            foreach (KeyValuePair<string, float> stat in Context.StatModifiers)
            {
                string category = StatCategory(entity, stat.Key);
                if (category == MaxHealthStat)
                    ApplyMaxHealth(entity, stat.Value);
                else
                    entity.Stats.Set(category, OwnStatCode, stat.Value, false);
            }
            SetFall(entity, Context, OwnStatCode, true);
        }

        private void RemoveStats(EntityPlayer entity)
        {
            foreach (string stat in Context.StatModifiers.Keys)
            {
                string category = StatCategory(entity, stat);
                entity.Stats.Remove(category, OwnStatCode);
                if (category == MaxHealthStat)
                    entity.GetBehavior<EntityBehaviorHealth>()?.MarkDirty();
            }
            SetFall(entity, Context, OwnStatCode, false);
        }

        // The stat is a fraction of max health.
        private void ApplyMaxHealth(EntityPlayer entity, float fraction)
        {
            EntityBehaviorHealth health = entity.GetBehavior<EntityBehaviorHealth>();
            if (health == null)
                return;

            entity.Stats.Remove(MaxHealthStat, OwnStatCode);
            health.UpdateMaxHealth();
            entity.Stats.Set(MaxHealthStat, OwnStatCode, health.MaxHealth * fraction, false);
            health.MarkDirty();
        }

        private void ApplyTimedHealth(EntityPlayer entity, int durationSec)
        {
            int ticks = Math.Max(1, (int)(durationSec / Context.TickSec));
            entity.ReceiveDamage(
                new DamageSource
                {
                    Source = EnumDamageSource.Internal,
                    Type = Context.ResolveDamageType(),
                    Duration = TimeSpan.FromSeconds(durationSec),
                    TicksPerDuration = ticks,
                    DamageOverTimeType = DamageOverTimeType,
                    IgnoreInvFrames = true,
                },
                Math.Abs(Context.Health * ticks)
            );
        }

        private void ApplyHealth(EntityPlayer entity)
        {
            if (Math.Abs(Context.Health) <= float.Epsilon)
                return;

            entity.ReceiveDamage(
                new DamageSource
                {
                    Source = EnumDamageSource.Internal,
                    Type = Context.ResolveDamageType(),
                    IgnoreInvFrames = true,
                },
                Math.Abs(Context.Health)
            );
        }

        // Stat categories are case-sensitive, so one written in any case (commands lowercase ids)
        // is matched to the entity's own.
        private static string StatCategory(EntityPlayer entity, string stat)
        {
            foreach (KeyValuePair<string, EntityFloatStats> category in entity.Stats)
            {
                if (string.Equals(category.Key, stat, StringComparison.OrdinalIgnoreCase))
                    return category.Key;
            }
            return stat;
        }
    }
}
