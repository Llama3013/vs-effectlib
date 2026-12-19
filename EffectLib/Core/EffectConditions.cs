using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace EffectLib
{
    /// <summary>
    /// Another mod adds its own in its ModSystem's Start, e.g. EffectValues.Register("mymod:mana", player => ...). A reader returns
    /// null when the value doesn't apply to the player, which fails the condition.
    /// </summary>
    public static class EffectValues
    {
        private static readonly ConcurrentDictionary<string, System.Func<EntityPlayer, double?>> readers = new(
            StringComparer.OrdinalIgnoreCase
        );

        static EffectValues()
        {
            Register(
                "healthPercent",
                p => p.GetBehavior<EntityBehaviorHealth>() is { MaxHealth: > 0 } h ? h.Health / h.MaxHealth : null
            );
            Register(
                "saturationPercent",
                p => p.GetBehavior<EntityBehaviorHunger>() is { MaxSaturation: > 0 } h ? h.Saturation / h.MaxSaturation : null
            );
            Register("temporalStability", p => p.GetBehavior<EntityBehaviorTemporalStabilityAffected>()?.OwnStability);
            Register(
                "light",
                p => p.World.BlockAccessor.GetLightLevel(p.Pos.AsBlockPos.Up(), EnumLightLevelType.MaxTimeOfDayLight)
            );
            Register("hourOfDay", p => p.World.Calendar?.HourOfDay);
            Register("month", p => p.World.Calendar?.Month);
            Register("dayOfYear", p => p.World.Calendar?.DayOfYear);
            Register(
                "temperature",
                p => p.World.BlockAccessor.GetClimateAt(p.Pos.AsBlockPos, EnumGetClimateMode.NowValues)?.Temperature
            );
            Register("bodyTemperature", p => p.GetBehavior<EntityBehaviorBodyTemperature>()?.CurBodyTemperature);
            Register("altitude", p => p.Pos.Y - p.World.SeaLevel);
            Register("underwater", p => p.IsEyesSubmerged() ? 1 : 0);
        }

        public static void Register(string name, System.Func<EntityPlayer, double?> reader)
        {
            if (!string.IsNullOrWhiteSpace(name) && reader != null)
                readers[name] = reader;
        }

        public static bool IsKnown(string name) => name != null && readers.ContainsKey(name);

        public static IEnumerable<string> Names => readers.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase);

        // A reader that throws counts as "doesn't apply" rather than breaking the effect.
        public static double? Read(string name, EntityPlayer player)
        {
            if (name == null || !readers.TryGetValue(name, out System.Func<EntityPlayer, double?> reader))
                return null;

            try
            {
                return reader(player);
            }
            catch (Exception err)
            {
                player.Api.Logger.Error("[EffectLib] Reading effect value {0} threw.", name);
                player.Api.Logger.Error(err);
                return null;
            }
        }
    }

    /// <summary>
    /// Passes while a value is between Min and Max, both included; either can be left out. A Min
    /// above the Max wraps around, e.g. hourOfDay 20 to 6 is the night.
    /// </summary>
    public sealed record EffectCondition(string Value, double? Min, double? Max)
    {
        public bool Passes(EntityPlayer player)
        {
            double? read = EffectValues.Read(Value, player);
            if (read is not double value)
                return false;

            bool aboveMin = !Min.HasValue || value >= Min.Value;
            bool belowMax = !Max.HasValue || value <= Max.Value;
            return Min > Max ? aboveMin || belowMax : aboveMin && belowMax;
        }

        public static bool AllPass(EntityPlayer player, EffectContext ctx) =>
            ctx.Conditions.All(condition => condition.Passes(player));

        public static EffectCondition Parse(JsonObject json)
        {
            string value = json["value"].AsString();
            return string.IsNullOrWhiteSpace(value)
                ? null
                : new EffectCondition(
                    value,
                    json["min"].Exists ? json["min"].AsDouble() : null,
                    json["max"].Exists ? json["max"].AsDouble() : null
                );
        }
    }
}
