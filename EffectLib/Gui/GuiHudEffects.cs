using System;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

#pragma warning disable IDE0130
namespace EffectLib
#pragma warning restore IDE0130
{
    public class GuiHudEffects : HudElement
    {
        private sealed class TrackedEffect
        {
            public string Id;
            public string Name;
            public AssetLocation Source;
            public long AppliedToken;
            public long ExpiryMs;
            public double ExpiresAtHours;
            public float PotencyMul;
            public int Stacks = 1;
            public string[] ExtraLines;
            public float ChangeToken;
            public bool Synthetic;
            public string[] DetailLines;
            public bool Endless;
            public bool Dormant;
            public bool IconResolved;
            public int IconTextureId;
            public ItemSlot IconSlot;
            public ElementBounds IconBounds;
        }

        public override string ToggleKeyCombinationCode => HotkeyToggle;
        public override bool Focusable => false;

        public const string HotkeyToggle = "effectlibtogglehud";
        public const string HotkeyMove = "effectlibmovehud";
        public const string HotkeyStyle = "effectlibstylehud";
        public const string SettingPosition = "effectlibHudPosition";
        public const string SettingStyle = "effectlibHudStyle";
        public const string SettingEnabled = "effectlibHudEnabled";
        public const string SettingAutoEnabled = "effectlibHudAutoEnabled";

        private const int IconSize = 40;
        private const int IconPad = 4;
        private const int TimerHeight = 20;
        private const int BlinkSec = 15;

        // Dormant effects' icons are drawn darkened.
        private static readonly Vec4f DormantTint = new(0.4f, 0.4f, 0.4f, 1f);
        private static readonly int DormantTintArgb = ColorUtil.ColorFromRgba(100, 100, 100, 255);

        private static readonly AssetLocation activeEffectHudTexture = new(
            "effectlib:textures/hud/activeeffecthud.png"
        );

        private const string GrownRowId = "effectlib:grown";
        private const string ShrunkRowId = "effectlib:shrunk";

        private readonly Dictionary<string, TrackedEffect> tracked = [];
        private readonly List<TrackedEffect> ordered = [];
        private Dictionary<string, ItemStack> iconStacks;
        private GuiComposer current;
        private long timerListenerId;
        private EntityPlayer listeningEntity;

        private long ClientNowMs => capi.InWorldEllapsedMilliseconds;
        private bool CompactStyle => capi.Settings.Int[SettingStyle] == 1;

        public GuiHudEffects(ICoreClientAPI capi)
            : base(capi)
        {
            this.capi = capi;
            RebuildComposer();
        }

        public void HookPlayer()
        {
            EntityPlayer entity = capi.World.Player?.Entity;
            if (entity == null || ReferenceEquals(entity, listeningEntity))
                return;

            listeningEntity = entity;
            entity.WatchedAttributes.RegisterModifiedListener(
                EffectManager.PersistKey,
                OnEffectsChanged
            );
            entity.WatchedAttributes.RegisterModifiedListener(
                UtilityEffects.SizeDeltaAttr,
                OnEffectsChanged
            );

            OnEffectsChanged();
        }

        private void OnEffectsChanged()
        {
            EntityPlayer entity = capi.World.Player?.Entity;
            if (entity == null)
                return;

            bool changed = false;
            ITreeAttribute tree = entity.WatchedAttributes.GetTreeAttribute(
                EffectManager.PersistKey
            );

            if (tree != null)
            {
                foreach (KeyValuePair<string, IAttribute> pair in tree)
                {
                    if (pair.Value is not ITreeAttribute record)
                        continue;

                    long token = record.GetLong("appliedAt");
                    bool dormant = record.GetBool("dormant");
                    if (
                        tracked.TryGetValue(pair.Key, out TrackedEffect existing)
                        && existing.AppliedToken == token
                    )
                    {
                        // Switching on or off keeps the timer, but changes which stats it shows.
                        if (existing.Dormant != dormant)
                        {
                            existing.Dormant = dormant;
                            existing.DetailLines = null;
                            changed = true;
                        }
                        continue;
                    }

                    AssetLocation source = record.HasAttribute("source")
                        ? new AssetLocation(record.GetString("source"))
                        : null;
                    if (EffectRegistry.HideHudOf(pair.Key, source))
                        continue;

                    int remainingSec = record.GetInt("remainingSec");
                    bool endless = remainingSec < 0;
                    tracked[pair.Key] = new TrackedEffect
                    {
                        Id = pair.Key,
                        Name = record.GetString("name", ""),
                        Source = source,
                        AppliedToken = token,
                        Endless = endless,
                        ExpiryMs = endless ? long.MaxValue : ClientNowMs + remainingSec * 1000L,
                        ExpiresAtHours = endless ? 0 : record.GetDouble("expiresAtHours"),
                        PotencyMul = record.GetFloat("strengthMul", 1f),
                        Stacks = record.GetInt("stacks", 1),
                        Dormant = dormant,
                    };
                    changed = true;
                }
            }

            SyncSizeRow(entity, ref changed);

            List<string> removed = null;
            foreach (KeyValuePair<string, TrackedEffect> pair in tracked)
            {
                if (pair.Value.Synthetic)
                    continue;
                if (tree?.HasAttribute(pair.Key) != true)
                    (removed ??= []).Add(pair.Key);
            }
            if (removed != null)
            {
                foreach (string id in removed)
                    tracked.Remove(id);
                changed = true;
            }

            if (changed && IsOpened())
                RebuildComposer();
            UpdateTimerListener();
        }

        private void SyncSizeRow(EntityPlayer entity, ref bool changed)
        {
            float sizeDelta = entity.WatchedAttributes.GetFloat(UtilityEffects.SizeDeltaAttr, 0f);
            bool active = Math.Abs(sizeDelta) > 0.001f;

            string wantId = sizeDelta > 0 ? GrownRowId : ShrunkRowId;
            string dropId = sizeDelta > 0 ? ShrunkRowId : GrownRowId;

            if (tracked.Remove(dropId))
                changed = true;
            if (!active)
            {
                if (tracked.Remove(wantId))
                    changed = true;
                return;
            }

            if (
                tracked.TryGetValue(wantId, out TrackedEffect existing)
                && Math.Abs(existing.ChangeToken - sizeDelta) < 0.0001f
            )
                return;

            string label = Lang.Get(sizeDelta > 0 ? "effectlib:grown" : "effectlib:shrunk");
            tracked[wantId] = new TrackedEffect
            {
                Id = wantId,
                Name = label,
                Synthetic = true,
                Endless = true,
                ExpiryMs = long.MaxValue,
                ChangeToken = sizeDelta,
                ExtraLines = [Lang.Get("effectlib:size-blocks", sizeDelta.ToString("+0.0#;-0.0#"))],
            };
            changed = true;
        }

        private void RebuildComposer()
        {
            ordered.Clear();
            ordered.AddRange(tracked.Values);
            ordered.Sort((a, b) => a.ExpiryMs.CompareTo(b.ExpiryMs));

            EnumDialogArea hudPosition = (EnumDialogArea)capi.Settings.Int[SettingPosition];
            if (hudPosition == EnumDialogArea.None)
            {
                hudPosition = EnumDialogArea.RightBottom;
            }

            GuiComposer previous = current;

            if (ordered.Count > 0 && !CompactStyle)
                current = ComposeExpanded(hudPosition);
            else
                current = ComposeCompact(hudPosition);

            current.Compose();
            SingleComposer = current;
            previous?.Dispose();

            RefreshTimerVisuals();
        }

        private GuiComposer ComposeCompact(EnumDialogArea hudPosition)
        {
            ElementBounds hudBounds = ElementBounds.Fixed(hudPosition, 0, 0, 100, 100);
            GuiComposer composer = capi.Gui.CreateCompo("effecthud", hudBounds);

            if (ordered.Count == 0)
                return composer;

            CairoFont font = CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.2);
            return composer
                .AddImage(hudBounds.ForkChild(), activeEffectHudTexture)
                .AddHoverText(
                    BuildCompactTooltip(),
                    font,
                    250,
                    hudBounds.ForkChild(),
                    "effectstatus"
                );
        }

        private GuiComposer ComposeExpanded(EnumDialogArea hudPosition)
        {
            int count = ordered.Count;
            double totalWidth = count * IconSize + (count - 1) * IconPad;
            ElementBounds hudBounds = ElementBounds.Fixed(
                hudPosition,
                0,
                0,
                totalWidth,
                IconSize + TimerHeight
            );
            CairoFont hoverFont = CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.2);
            CairoFont timerFont = CairoFont
                .WhiteSmallText()
                .WithOrientation(EnumTextOrientation.Center);

            GuiComposer composer = capi.Gui.CreateCompo("effecthud", hudBounds);

            for (int i = 0; i < count; i++)
            {
                TrackedEffect effect = ordered[i];
                double x = i * (IconSize + IconPad);

                ElementBounds iconBounds = ElementBounds.Fixed(x, 0, IconSize, IconSize);
                ElementBounds timerBounds = ElementBounds.Fixed(
                    x - IconPad / 2.0,
                    IconSize,
                    IconSize + IconPad,
                    TimerHeight
                );
                hudBounds.WithChild(iconBounds);
                hudBounds.WithChild(timerBounds);

                effect.IconBounds = iconBounds;
                ResolveIcon(effect);
                BuildDetails(effect);

                composer
                    .AddHoverText(
                        BuildExpandedTooltip(effect),
                        hoverFont,
                        250,
                        iconBounds,
                        "hover-" + effect.Id
                    )
                    .AddDynamicText("", timerFont, timerBounds, "timer-" + effect.Id);
            }

            return composer;
        }

        private void ResolveIcon(TrackedEffect effect)
        {
            if (effect.IconResolved)
                return;
            effect.IconResolved = true;

            AssetLocation texLoc = effect.Synthetic
                ? new AssetLocation(
                    EffectRegistry.DefaultDomain,
                    "textures/hud/effects/" + (effect.Id == GrownRowId ? "grown" : "shrunk") + ".png"
                )
                : EffectRegistry.IconTextureOf(effect.Id, effect.Source);

            if (texLoc != null && capi.Assets.TryGet(texLoc) != null)
            {
                effect.IconTextureId = capi.Render.GetOrLoadTexture(texLoc);
                return;
            }

            ItemStack stack =
                StackFor(EffectRegistry.IconSourceOf(effect.Id, effect.Source))
                ?? StackForEffectItem(effect.Id);
            if (stack != null)
                effect.IconSlot = new DummySlot(stack);
        }

        private ItemStack StackFor(AssetLocation code)
        {
            if (code == null)
                return null;

            Item item = capi.World.GetItem(code);
            if (item != null)
                return new ItemStack(item);

            Block block = capi.World.GetBlock(code);
            return block == null ? null : new ItemStack(block);
        }

        private ItemStack StackForEffectItem(string effectId)
        {
            if (iconStacks == null)
            {
                iconStacks = [];
                foreach (CollectibleObject coll in EnumerateCollectibles())
                {
                    JsonObject def = coll?.Attributes?["effectinfo"];
                    if (def?.Exists != true)
                        continue;
                    string id = EffectIds.Read(def, "effectId", coll);
                    if (!string.IsNullOrEmpty(id))
                        iconStacks.TryAdd(id, new ItemStack(coll));
                }
            }
            return iconStacks.GetValueOrDefault(effectId);
        }

        private IEnumerable<CollectibleObject> EnumerateCollectibles()
        {
            foreach (Item item in capi.World.Items)
                yield return item;
            foreach (Block block in capi.World.Blocks)
                yield return block;
        }

        private void BuildDetails(TrackedEffect effect)
        {
            if (effect.DetailLines != null)
                return;

            EntityPlayer entity = capi.World.Player?.Entity;
            if (entity == null)
                return;

            List<string> lines = [];
            string statCode = AppliedEffect.StatCode(effect.Id);

            // Stats come from the entity, so they show what was actually applied.
            foreach (KeyValuePair<string, EntityFloatStats> stat in entity.Stats)
            {
                if (!stat.Value.ValuesByKey.TryGetValue(statCode, out EntityStat<float> value))
                    continue;

                if (stat.Key == "maxhealthExtraPoints")
                {
                    float hp = (float)Math.Round(value.Value, MidpointRounding.AwayFromZero);
                    lines.Add($"{Label(stat.Key)}: +{hp}");
                }
                else
                {
                    float percent = (float)
                        Math.Round(value.Value * 100, MidpointRounding.AwayFromZero);
                    lines.Add($"{Label(stat.Key)}: {percent:+0;-0;0}%");
                }
            }

            EffectContext ctx = EffectRegistry.Build(effect.Id, effect.PotencyMul, effect.Source);
            if (ctx != null)
                lines.AddRange(EffectDescription.EffectLines(ctx, withStats: false));

            if (effect.ExtraLines != null)
                lines.AddRange(effect.ExtraLines);

            effect.DetailLines = [.. lines];
        }

        private static string Label(string key) => Lang.GetIfExists("effectlib:" + key) ?? key;

        private static string DisplayName(TrackedEffect effect)
        {
            string name = string.IsNullOrEmpty(effect.Name) ? effect.Id : effect.Name;
            return effect.Stacks > 1 ? $"{name} x{effect.Stacks}" : name;
        }

        private static string BuildExpandedTooltip(TrackedEffect effect)
        {
            StringBuilder sb = new();
            sb.Append(DisplayName(effect));
            if (effect.Dormant)
                sb.AppendLine().Append(Lang.Get("effectlib:effect-dormant"));
            foreach (string line in effect.DetailLines ?? [])
            {
                sb.AppendLine();
                sb.Append(line);
            }
            return sb.ToString();
        }

        private string BuildCompactTooltip()
        {
            long now = ClientNowMs;
            StringBuilder sb = new();
            sb.Append(Lang.Get("effectlib:effects-active"));
            foreach (TrackedEffect effect in ordered)
            {
                BuildDetails(effect);
                sb.AppendLine();
                sb.Append(
                    effect.Endless
                        ? DisplayName(effect)
                        : $"{DisplayName(effect)} - {TimerText(effect, now)}"
                );
                if (effect.Dormant)
                    sb.AppendLine().Append("  ").Append(Lang.Get("effectlib:effect-dormant"));
                foreach (string line in effect.DetailLines ?? [])
                {
                    sb.AppendLine();
                    sb.Append("  ").Append(line);
                }
            }
            return sb.ToString();
        }

        private static int RemainingSec(TrackedEffect effect, long nowMs)
        {
            if (effect.ExpiryMs == long.MaxValue)
                return int.MaxValue;
            return (int)Math.Max(0L, (effect.ExpiryMs - nowMs + 999) / 1000);
        }

        private string TimerText(TrackedEffect effect, long nowMs) =>
            effect.ExpiresAtHours > 0
                ? CalendarTime.Countdown(effect.ExpiresAtHours - capi.World.Calendar.TotalHours)
                : FormatTime(RemainingSec(effect, nowMs));

        private void SyncCalendarExpiry(long nowMs)
        {
            foreach (TrackedEffect effect in ordered)
                if (effect.ExpiresAtHours > 0)
                    effect.ExpiryMs =
                        nowMs
                        + (long)(
                            Math.Max(0, effect.ExpiresAtHours - capi.World.Calendar.TotalHours)
                            * CalendarTime.RealSecondsPerHour
                            * 1000
                        );
        }

        private static string FormatTime(int sec)
        {
            return sec >= 3600
                ? $"{sec / 3600}:{sec / 60 % 60:00}:{sec % 60:00}"
                : $"{sec / 60}:{sec % 60:00}";
        }

        private void UpdateTimerListener()
        {
            bool needed = IsOpened() && tracked.Count > 0;
            if (needed && timerListenerId == 0)
            {
                timerListenerId = capi.World.RegisterGameTickListener(OnTimerTick, 1000);
            }
            else if (!needed && timerListenerId != 0)
            {
                capi.World.UnregisterGameTickListener(timerListenerId);
                timerListenerId = 0;
            }
        }

        private void OnTimerTick(float dt)
        {
            RefreshTimerVisuals();
        }

        private void RefreshTimerVisuals()
        {
            if (ordered.Count == 0)
                return;

            long now = ClientNowMs;
            SyncCalendarExpiry(now);
            if (CompactStyle)
            {
                current.GetHoverText("effectstatus")?.SetNewText(BuildCompactTooltip());
            }
            else
            {
                foreach (TrackedEffect effect in ordered)
                {
                    current
                        .GetDynamicText("timer-" + effect.Id)
                        ?.SetNewText(effect.Endless ? "" : TimerText(effect, now));
                }
            }
        }

        public override void OnRenderGUI(float deltaTime)
        {
            base.OnRenderGUI(deltaTime);

            if (CompactStyle || ordered.Count == 0)
                return;

            capi.Render.GlPushMatrix();
            capi.Render.GlTranslate(0, 0, -150);

            long now = ClientNowMs;
            foreach (TrackedEffect effect in ordered)
            {
                ElementBounds bounds = effect.IconBounds;
                if (bounds == null)
                    continue;

                if (
                    !capi.IsGamePaused
                    && effect.ExpiryMs - now < BlinkSec * 1000L
                    && now / 400 % 2 == 0
                )
                    continue;

                if (effect.IconTextureId != 0)
                {
                    capi.Render.Render2DTexture(
                        effect.IconTextureId,
                        (float)bounds.renderX,
                        (float)bounds.renderY,
                        (float)bounds.OuterWidth,
                        (float)bounds.OuterHeight,
                        50f,
                        effect.Dormant ? DormantTint : null
                    );
                }
                else if (effect.IconSlot != null)
                {
                    capi.Render.RenderItemstackToGui(
                        effect.IconSlot,
                        bounds.renderX + bounds.OuterWidth / 2,
                        bounds.renderY + bounds.OuterHeight / 2,
                        100,
                        (float)(bounds.OuterWidth * 0.55),
                        effect.Dormant ? DormantTintArgb : ColorUtil.WhiteArgb,
                        true,
                        false,
                        false
                    );
                }
            }

            capi.Render.GlPopMatrix();
        }

        public void CyclePosition()
        {
            EnumDialogArea newPosition = SingleComposer.Bounds.Alignment + 1;
            switch (newPosition)
            {
                case EnumDialogArea.LeftFixed:
                    newPosition = EnumDialogArea.RightTop;
                    break;

                case EnumDialogArea.RightFixed:
                    newPosition = EnumDialogArea.LeftTop;
                    break;

                default:
                    break;
            }

            capi.Settings.Int[SettingPosition] = (int)newPosition;
            RebuildComposer();
        }

        public void ToggleStyle()
        {
            capi.Settings.Int[SettingStyle] = CompactStyle ? 0 : 1;
            if (IsOpened())
                RebuildComposer();
        }

        public override bool TryOpen()
        {
            bool opened = base.TryOpen();
            if (opened)
            {
                HookPlayer();
                RebuildComposer();
                UpdateTimerListener();
            }
            return opened;
        }

        public override bool TryClose()
        {
            if (timerListenerId != 0)
            {
                capi.World.UnregisterGameTickListener(timerListenerId);
                timerListenerId = 0;
            }
            return base.TryClose();
        }

        public override void OnOwnPlayerDataReceived()
        {
            base.OnOwnPlayerDataReceived();
            HookPlayer();
            RebuildComposer();
        }

#pragma warning disable CA1816
        public override void Dispose()
#pragma warning restore CA1816
        {
            if (timerListenerId != 0)
            {
                capi.World.UnregisterGameTickListener(timerListenerId);
                timerListenerId = 0;
            }

            current?.Dispose();
            current = null;

            base.Dispose();
        }
    }
}
