using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

#pragma warning disable IDE0130
namespace EffectLib
#pragma warning restore IDE0130
{
    [HarmonyPatch(typeof(EntityPlayer), "LightHsv", MethodType.Getter)]
    internal static class GlowPatch
    {
        // The engine's light format, same as a block's lightHsv: hue 0-63, saturation 0-7,
        // strength 0-31. This is the vanilla game's values.
        public const int MaxGlowHue = 63;
        public const int MaxGlowSaturation = 7;
        public const int MaxGlowStrength = 31;

        public static void Postfix(EntityPlayer __instance, ref byte[] __result)
        {
            int glowStrength = __instance.WatchedAttributes.GetInt(EffectAttr.GlowStrength);
            if (glowStrength <= 0 || __instance.Player?.WorldData.CurrentGameMode == EnumGameMode.Spectator)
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
