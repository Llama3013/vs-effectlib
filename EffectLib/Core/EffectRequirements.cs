using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace EffectLib
{
    // Limits an effect to players of certain character classes or traits. A player's traits are
    // their class's traits plus any "extraTraits" another mod has given them, same as vanilla's
    // CharacterSystem.HasTrait. Every list that's set must pass: a requires list needs any one of
    // its entries, an excludes list fails on any one of its entries.
    public static class EffectRequirements
    {
        internal const string ClassAttr = "characterClass";
        internal const string ExtraTraitsAttr = "extraTraits";

        public static bool IsLimited(EffectContext ctx) =>
            ctx.RequiresClass.Count > 0
            || ctx.ExcludesClass.Count > 0
            || ctx.RequiresTraits.Count > 0
            || ctx.ExcludesTraits.Count > 0;

        public static bool Allows(EntityPlayer player, EffectContext ctx)
        {
            if (ctx == null || !IsLimited(ctx))
                return true;
            if (player == null)
                return false;

            string classCode = player.WatchedAttributes.GetString(ClassAttr);
            if (ctx.RequiresClass.Count > 0 && !Contains(ctx.RequiresClass, classCode))
                return false;
            if (Contains(ctx.ExcludesClass, classCode))
                return false;

            if (ctx.RequiresTraits.Count == 0 && ctx.ExcludesTraits.Count == 0)
                return true;

            HashSet<string> traits = TraitsOf(player, classCode);
            if (ctx.RequiresTraits.Count > 0 && !ctx.RequiresTraits.Any(traits.Contains))
                return false;
            return !ctx.ExcludesTraits.Any(traits.Contains);
        }

        private static HashSet<string> TraitsOf(EntityPlayer player, string classCode)
        {
            HashSet<string> traits = new(StringComparer.OrdinalIgnoreCase);

            CharacterSystem characters = player.Api?.ModLoader.GetModSystem<CharacterSystem>();
            if (
                classCode != null
                && characters?.characterClassesByCode.TryGetValue(classCode, out CharacterClass charClass) == true
                && charClass.Traits != null
            )
                traits.UnionWith(charClass.Traits);

            string[] extraTraits = player.WatchedAttributes.GetStringArray(ExtraTraitsAttr);
            if (extraTraits != null)
                traits.UnionWith(extraTraits);

            return traits;
        }

        private static bool Contains(List<string> codes, string code) =>
            code != null && codes.Contains(code, StringComparer.OrdinalIgnoreCase);

        public static IEnumerable<string> Lines(EffectContext ctx)
        {
            if (ctx.RequiresClass.Count > 0)
                yield return Lang.Get("effectlib:requires-class", Names(ctx.RequiresClass, "characterclass-"));
            if (ctx.ExcludesClass.Count > 0)
                yield return Lang.Get("effectlib:excludes-class", Names(ctx.ExcludesClass, "characterclass-"));
            if (ctx.RequiresTraits.Count > 0)
                yield return Lang.Get("effectlib:requires-traits", Names(ctx.RequiresTraits, "traitname-"));
            if (ctx.ExcludesTraits.Count > 0)
                yield return Lang.Get("effectlib:excludes-traits", Names(ctx.ExcludesTraits, "traitname-"));
        }

        private static string Names(List<string> codes, string langPrefix) =>
            string.Join(", ", codes.Select(code => Lang.GetIfExists("game:" + langPrefix + code) ?? code));
    }
}
