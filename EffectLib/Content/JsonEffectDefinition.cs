using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace EffectLib
{
    public static class JsonEffectDefinition
    {
        // domain qualifies plain ids in resetEffectIds - the declaring item's mod, see EffectIds.
        public static void Apply(EffectContext ctx, JsonObject def, string domain = null)
        {
            if (ctx == null || def == null)
                return;

            ctx.ResetsEffects = def["resetsEffects"].AsBool();
            ctx.ReplaceIfActive = def["replaceIfActive"].AsBool();
            ctx.Notify = def["notify"].AsBool(true);
            ctx.KeepOnDeath = def["keepOnDeath"].AsBool();
            bool calendar = def["calendarTime"].AsBool();
            if (calendar && Enum.TryParse(def["calendarUnit"].AsString(), true, out EnumCalendarUnit unit))
                ctx.CalendarUnit = unit;

            double duration = def["duration"].AsDouble();
            if (duration < 0)
                ctx.Duration = EffectContext.EndlessDuration;
            else if (calendar)
                ctx.SetCalendarHours(CalendarTime.ToHours(duration, ctx.CalendarUnit));
            else
                ctx.Duration = (int)duration;
            ctx.RepeatSec = def["repeatSec"].AsFloat();
            ctx.Chance = Math.Clamp(def["chance"].AsFloat(1f), 0f, 1f);

            if (Enum.TryParse(def["stacking"].AsString(), true, out EnumEffectStacking stacking))
                ctx.Stacking = stacking;
            ctx.MaxStacks = Math.Max(1, def["maxStacks"].AsInt(EffectContext.DefaultMaxStacks));
            if (Enum.TryParse(def["stackDecay"].AsString(), true, out EnumStackDecay decay))
                ctx.StackDecay = decay;
            // The cap counts in the same unit as the duration.
            if (ctx.IsCalendar)
                ctx.SetMaxCalendarHours(CalendarTime.ToHours(def["maxDuration"].AsDouble(), ctx.CalendarUnit));
            else
                ctx.MaxDurationSec = Math.Max(0, def["maxDuration"].AsInt());

            string[] resetDomains = def["resetDomains"].AsArray<string>(null);
            if (resetDomains != null)
                ctx.ResetDomains.AddRange(resetDomains.Where(d => !string.IsNullOrWhiteSpace(d)));

            string[] resetEffectIds = def["resetEffectIds"].AsArray<string>(null);
            if (resetEffectIds != null)
                ctx.ResetEffectIds.AddRange(
                    resetEffectIds.Select(id => EffectIds.Qualify(id, domain)).Where(id => id != null)
                );

            ctx.RequiresClass.AddRange(def["requiresClass"].AsArray<string>([]));
            ctx.ExcludesClass.AddRange(def["excludesClass"].AsArray<string>([]));
            ctx.RequiresTraits.AddRange(def["requiresTraits"].AsArray<string>([]));
            ctx.ExcludesTraits.AddRange(def["excludesTraits"].AsArray<string>([]));
            ctx.Conditions.AddRange(
                (def["conditions"].AsArray() ?? []).Select(EffectCondition.Parse).Where(c => c != null)
            );

            Dictionary<string, float> stats = def["stats"]
                .AsObject<Dictionary<string, float>>(null);
            if (stats != null)
            {
                foreach (KeyValuePair<string, float> stat in stats)
                    ctx.AddStat(stat.Key, stat.Value);
            }

            float health = def["health"].AsFloat();
            if (Math.Abs(health) > float.Epsilon)
            {
                ctx.SetHealth(health);
                ctx.TickSec = def["tickSec"].AsFloat();

                string damageType = def["damageType"].AsString();
                if (
                    !string.IsNullOrWhiteSpace(damageType)
                    && Enum.TryParse(damageType, true, out EnumDamageType parsed)
                )
                    ctx.DamageType = parsed;
            }

            ctx.GlowStrength = def["glowStrength"].AsInt();
            ctx.GlowHue = def["glowHue"].AsInt();
            ctx.GlowSaturation = def["glowSaturation"].AsInt();
            ctx.TemporalStabilityGain = def["temporalStabilityGain"].AsFloat();
            ctx.RetainedNutrition = def["retainedNutrition"].AsFloat();
            ctx.SizeChange = def["sizeChange"].AsFloat();
            ctx.SizePermanent = def["sizePermanent"].AsBool();
            ctx.SizeMinHeight = def["sizeMinHeight"].AsFloat();
            ctx.SizeMaxHeight = def["sizeMaxHeight"].AsFloat();
            ctx.FallDamageReduction = def["fallDamageReduction"].AsFloat();

            ctx.WaterBreathe = def["waterBreathe"].AsBool();
            ctx.ColdResist = def["coldResist"].AsBool();
            ctx.CanClimbAnywhere = def["canClimbAnywhere"].AsBool();
            ctx.CanFly = def["canFly"].AsBool();
            ctx.Respawn = def["respawn"].AsBool();
            ctx.ReturnToDeath = def["returnToDeath"].AsBool();
            ctx.Reshape = def["reshape"].AsBool();
            ctx.BlockRecallOnVessel = def["blockRecallOnVessel"].AsBool(true);
            ctx.BlockRecallOnMount = def["blockRecallOnMount"].AsBool();
            ctx.BlockReshapeReentry = def["blockReshapeReentry"].AsBool(true);

            ctx.KnockbackResistance = def["knockbackResistance"].AsFloat();
            ctx.NoFallDamage = def["noFallDamage"].AsBool();
            ctx.DisableClimbing = def["disableClimbing"].AsBool();
            ctx.ClimbTouchDistance = def["climbTouchDistance"].AsFloat();
            ctx.Weight = def["weight"].AsFloat();
            ctx.NoGravity = def["noGravity"].AsBool();
        }

        // Reads a behavior's own effect definition attribute and its id, warning when either is
        // missing.
        public static bool TryReadOwn(
            CollectibleObject collObj,
            string attributeKey,
            string idField,
            string behaviorName,
            ILogger logger,
            out JsonObject def,
            out string effectId
        )
        {
            effectId = null;
            def = collObj.Attributes?[attributeKey];
            if (def?.Exists != true)
            {
                logger.Warning(
                    "[EffectLib] {0} has the {1} behavior but no '{2}' attribute, so it "
                        + "will do nothing.",
                    collObj.Code,
                    behaviorName,
                    attributeKey
                );
                return false;
            }

            effectId = EffectIds.Qualify(def[idField].AsString(), collObj.Code.Domain);
            if (string.IsNullOrWhiteSpace(effectId))
            {
                logger.Warning(
                    "[EffectLib] {0}'s '{1}' attribute has no '{2}' - give it one, e.g. "
                        + "\"{1}\": {{ \"{2}\": \"{3}:youreffectid\", ... }}. This item will do nothing.",
                    collObj.Code,
                    attributeKey,
                    idField,
                    collObj.Code.Domain
                );
                effectId = null;
                return false;
            }

            return true;
        }

        public static bool TryResolve(
            CollectibleObject content,
            string attributeKey,
            string idField,
            out string effectId
        )
        {
            JsonObject def = content?.Attributes?[attributeKey];
            effectId = EffectIds.Read(def, idField, content);
            if (string.IsNullOrWhiteSpace(effectId))
            {
                effectId = null;
                return false;
            }

            if (!EffectRegistry.IsReserved(effectId) && !EffectRegistry.IsRegistered(effectId, content.Code))
                RegisterFrom(effectId, content.Code.Domain, def, content.Code);

            return true;
        }

        public static void RegisterFrom(
            string effectId,
            string domain,
            JsonObject def,
            AssetLocation iconSource = null
        ) => RegisterFrom(effectId, domain, def, iconSource, null);

        // afterApply runs on every built context, after the JSON definition has been applied.
        public static void RegisterFrom(
            string effectId,
            string domain,
            JsonObject def,
            AssetLocation iconSource,
            EffectBuilder afterApply
        )
        {
            string[] channels = def["channels"].AsArray<string>(null);
            string exclusivityGroup = def["exclusivityGroup"].AsString();
            bool hideHud = def["hideHud"].AsBool();

            string hudIcon = def["hudIcon"].AsString();
            AssetLocation iconTexture = string.IsNullOrWhiteSpace(hudIcon)
                ? null
                : AssetLocation.Create(hudIcon, string.IsNullOrWhiteSpace(domain) ? EffectRegistry.DefaultDomain : domain);

            EffectRegistry.Register(
                effectId,
                ctx =>
                {
                    Apply(ctx, def, domain);
                    afterApply?.Invoke(ctx);
                },
                domain,
                iconSource,
                channels,
                exclusivityGroup,
                iconTexture,
                hideHud
            );

            // Build once now so definition problems (e.g. stats on an instant effect) are logged at
            // load, not on first use. A reserved id wasn't registered, so there's nothing to check.
            if (!EffectRegistry.IsReserved(effectId))
                EffectRegistry.Build(effectId, 1f, iconSource);
        }
    }
}
