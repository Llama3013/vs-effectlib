using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

namespace EffectLib
{
    public enum EnumEffectStacking
    {
        None,
        Intensity,
        Duration,
    }

    public enum EnumStackDecay
    {
        All,
        One,
    }

    public sealed class EffectContext
    {
        public const int EndlessDuration = -1;
        public const int DefaultMaxStacks = 5;

        public Dictionary<string, float> StatModifiers { get; } = [];

        public float PotencyMul { get; set; } = 1f;

        public float DurationMul { get; set; } = 1f;

        public int Duration { get; set; }

        public bool IsEndless => Duration == EndlessDuration;

        // A calendar effect lasts CalendarHours of in-game time instead of Duration real seconds.
        // Duration then holds the real-time equivalent at the current speed of time, for whatever
        // still runs on real timers (creatures, carry cooldowns) - see CalendarTime.
        public double CalendarHours { get; private set; }

        // Endless or instant overrides it - e.g. a passive carry effect is always endless.
        public bool IsCalendar => CalendarHours > 0 && Duration > 0;

        // The unit the duration was written in, for its description.
        public EnumCalendarUnit CalendarUnit { get; set; } = EnumCalendarUnit.Hours;

        public double MaxCalendarHours { get; private set; }

        public void SetCalendarHours(double hours)
        {
            CalendarHours = Math.Max(0, hours);
            Duration = CalendarHours > 0 ? CalendarTime.ToRealSeconds(CalendarHours) : 0;
        }

        public void SetMaxCalendarHours(double hours)
        {
            MaxCalendarHours = Math.Max(0, hours);
            MaxDurationSec = MaxCalendarHours > 0 ? CalendarTime.ToRealSeconds(MaxCalendarHours) : 0;
        }

        public double CapCalendarHours(double hours) =>
            MaxCalendarHours > 0 ? Math.Min(hours, MaxCalendarHours) : hours;

        public bool ResetsEffects { get; set; }

        public bool ReplaceIfActive { get; set; }

        public string ExclusivityGroup { get; set; }

        public bool Notify { get; set; } = true;

        // Survives the player's death instead of being cleared with everything else.
        public bool KeepOnDeath { get; set; }

        // The item the effect came from, if any. Icons use the registration's IconSource.
        public AssetLocation Source { get; set; }

        public List<string> ResetDomains { get; } = [];

        public List<string> ResetEffectIds { get; } = [];

        public List<string> RequiresClass { get; } = [];
        public List<string> ExcludesClass { get; } = [];
        public List<string> RequiresTraits { get; } = [];
        public List<string> ExcludesTraits { get; } = [];

        // While any of these fail the effect is dormant: still running, but doing nothing.
        public List<EffectCondition> Conditions { get; } = [];
        public bool HasConditions => Conditions.Count > 0;

        public float Health { get; set; }

        public float TickSec { get; set; }

        public float RepeatSec { get; set; }
        public float Chance { get; set; } = 1f;
        public EnumEffectStacking Stacking { get; set; }
        public int MaxStacks { get; set; } = DefaultMaxStacks;
        public EnumStackDecay StackDecay { get; set; }
        public int MaxDurationSec { get; set; }

        public int Stacks { get; private set; } = 1;

        private StackBase stackBase;

        private sealed record StackBase(
            Dictionary<string, float> Stats,
            float Health,
            float KnockbackResistance,
            float FallDamageReduction,
            float Weight,
            float SizeChange
        );

        // Scales what the effect holds while active to n stacks of its unscaled values. One-time
        // actions (instant health, temporal stability, nutrition, a permanent size change) fire at
        // the same strength on every use, and flags, glow, climb distance and duration are left alone.
        public void SetStacks(int n)
        {
            n = Math.Max(1, n);
            stackBase ??= new StackBase(
                new Dictionary<string, float>(StatModifiers),
                Health,
                KnockbackResistance,
                FallDamageReduction,
                Weight,
                SizeChange
            );

            Stacks = n;
            foreach (KeyValuePair<string, float> stat in stackBase.Stats)
                StatModifiers[stat.Key] = stat.Value * n;
            Health = TickSec > 0 ? stackBase.Health * n : stackBase.Health;
            KnockbackResistance = stackBase.KnockbackResistance * n;
            FallDamageReduction = stackBase.FallDamageReduction * n;
            Weight = stackBase.Weight * n;
            SizeChange = PermanentSize ? stackBase.SizeChange : stackBase.SizeChange * n;
        }

        public EnumDamageType? DamageType { get; set; }

        public EnumDamageType ResolveDamageType() =>
            DamageType ?? (Health > 0 ? EnumDamageType.Heal : EnumDamageType.Poison);

        public float RetainedNutrition { get; set; }
        public float TemporalStabilityGain { get; set; }
        public bool Respawn { get; set; }
        public bool ReturnToDeath { get; set; }

        // Teleports the player away - the vessel and mount blocks apply to these.
        public bool Recalls => Respawn || ReturnToDeath;

        public bool Reshape { get; set; }
        public bool BlockRecallOnVessel { get; set; } = true;
        public bool BlockRecallOnMount { get; set; }
        public bool BlockReshapeReentry { get; set; } = true;
        public float SizeChange { get; set; }

        // Keeps the size change until death or a reset instead of wearing off with the effect.
        public bool SizePermanent { get; set; }

        // An instant effect has no duration to time its size change by, so it always lasts.
        public bool PermanentSize => SizePermanent || Duration == 0;

        public float SizeMinHeight { get; set; }
        public float SizeMaxHeight { get; set; }

        private int glowStrength;
        public int GlowStrength
        {
            get => glowStrength;
            set => glowStrength = Math.Clamp(value, 0, GlowPatch.MaxGlowStrength);
        }
        public int GlowHue { get; set; }
        public int GlowSaturation { get; set; }
        public bool WaterBreathe { get; set; }
        public bool ColdResist { get; set; }
        public float FallDamageReduction { get; set; }
        public bool CanClimbAnywhere { get; set; }
        public bool CanFly { get; set; }
        public float KnockbackResistance { get; set; }
        public bool NoFallDamage { get; set; }
        public bool DisableClimbing { get; set; }
        public float ClimbTouchDistance { get; set; }
        public float Weight { get; set; }
        public bool NoGravity { get; set; }

        public void AddStat(string key, float baseValue)
        {
            if (Math.Abs(baseValue) <= float.Epsilon)
                return;
            StatModifiers[key] = StatModifiers.GetValueOrDefault(key) + baseValue * PotencyMul;
        }

        public void SetHealth(float healthWithoutMul)
        {
            Health = healthWithoutMul * PotencyMul;
        }
    }
}
