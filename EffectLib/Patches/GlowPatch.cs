using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

#pragma warning disable IDE0130
namespace EffectLib
#pragma warning restore IDE0130
{
    [HarmonyPatch]
    internal static class GlowPatch
    {
        // The engine's light format, same as a block's lightHsv: hue 0-63, saturation 0-7,
        // strength 0-31. This is the vanilla game's values.
        public const int MaxGlowHue = 63;
        public const int MaxGlowSaturation = 7;
        public const int MaxGlowStrength = 31;

        // EntityPlayer overrides LightHsv without calling base, so both getters.
        public static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredPropertyGetter(typeof(Entity), nameof(Entity.LightHsv));
            yield return AccessTools.DeclaredPropertyGetter(typeof(EntityPlayer), nameof(EntityPlayer.LightHsv));
        }

        public static void Postfix(Entity __instance, ref byte[] __result)
        {
            int glowStrength = __instance.WatchedAttributes.GetInt(EffectAttr.GlowStrength);
            if (
                glowStrength <= 0
                || !__instance.Alive
                || (__instance as EntityPlayer)?.Player?.WorldData.CurrentGameMode == EnumGameMode.Spectator
            )
                return;

            // Merged, so a held light brighter than the glow isn't dimmed by it.
            __result = ColorUtil.MergeLightHSV(
                __result,
                [
                    (byte)Math.Clamp(__instance.WatchedAttributes.GetInt(EffectAttr.GlowHue), 0, MaxGlowHue),
                    (byte)Math.Clamp(__instance.WatchedAttributes.GetInt(EffectAttr.GlowSaturation), 0, MaxGlowSaturation),
                    (byte)Math.Clamp(glowStrength, 0, MaxGlowStrength),
                ]
            );
        }
    }
}
