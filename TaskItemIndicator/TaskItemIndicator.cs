using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.Quests;
using EFT.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TaskItemIndicator
{
    /// <summary>
    /// Backport of live's task item locator (EFT 1.0.5.0). The client has a dormant version of the UI
    /// (ActionPanel.ShowPointer + UIPointer.SenseSprite) but its sprite is unassigned, and ShowPointer is
    /// a bool so it could never carry a direction anyway. So the ring is drawn here instead.
    /// </summary>
    [BepInPlugin("com.vultify.taskitemindicator", "Task Item Indicator", "1.0.0")]
    public class TaskItemIndicatorPlugin : BaseUnityPlugin
    {
        // measured off BSG's reveal clip, three frames across two scenes: four arcs on the diagonals,
        // ~70 deg wide, ~20 deg gaps on the cardinals, outer r 7px / inner r 4px at 720p
        private static readonly float[] SegmentCentres = { 45f, 135f, 225f, 315f };
        private const float SegmentHalfWidth = 35f;
        private const float InnerRadiusFraction = 4f / 7f;
        private const float EndTaper = 0.72f;
        private const float ReferenceOuterRadius = 7f;
        private const float ReferenceScreenHeight = 720f;
        private const int Supersample = 4;

        // quests can complete mid raid, so the wanted set can't be built once at raid start
        private const float QuestRefreshInterval = 2f;

        private ConfigEntry<bool> _modEnabled;
        private ConfigEntry<float> _triggerDistance;
        private ConfigEntry<float> _scanInterval;
        private ConfigEntry<float> _ringScale;
        private ConfigEntry<float> _maxOpacity;
        private ConfigEntry<float> _unlitLevel;
        private ConfigEntry<float> _fadeInFraction;
        private ConfigEntry<float> _fadeSpeed;
        private ConfigEntry<float> _convergeDistance;
        private ConfigEntry<float> _directionSharpness;
        private ConfigEntry<bool> _hideWhileInteracting;

        private readonly HashSet<string> _wanted = new HashSet<string>();
        private readonly float[] _alpha = new float[4];
        private Image[] _arcs;
        private Canvas _canvas;
        private ActionPanel _actionPanel;
        private int _builtForHeight;
        private float _builtForScale;

        private float _nextScan;
        private float _nextQuestRefresh;
        private bool _hasTarget;
        private Vector3 _targetPosition;
        private float _targetDistance;
        private bool _loggedSenseSpriteState;
        private bool _loggedFirstTarget;

        private void Awake()
        {
            _modEnabled = Config.Bind(
                "1. General",
                "Enable Mod",
                true,
                "Master toggle - enables or disables the entire mod");

            _triggerDistance = Config.Bind(
                "2. Detection",
                "Trigger Distance",
                10f,
                new ConfigDescription(
                    "How close you have to get before the ring starts fading in, in metres",
                    new AcceptableValueRange<float>(1f, 50f)));

            _scanInterval = Config.Bind(
                "2. Detection",
                "Scan Interval",
                0.25f,
                new ConfigDescription(
                    "Seconds between proximity checks. Direction still updates every frame",
                    new AcceptableValueRange<float>(0.05f, 1f)));

            _ringScale = Config.Bind(
                "3. Appearance",
                "Ring Scale",
                1f,
                new ConfigDescription(
                    "Size multiplier. 1.0 matches live, which is tiny - about 14px across at 720p",
                    new AcceptableValueRange<float>(0.5f, 4f)));

            _maxOpacity = Config.Bind(
                "3. Appearance",
                "Max Opacity",
                0.85f,
                new ConfigDescription(
                    "Opacity of a fully lit arc",
                    new AcceptableValueRange<float>(0.1f, 1f)));

            _unlitLevel = Config.Bind(
                "3. Appearance",
                "Unlit Level",
                0.08f,
                new ConfigDescription(
                    "How visible an arc facing away from the item stays. Live sits around 0.05-0.15 of a lit arc - drop it toward 0 if the direction is still hard to read",
                    new AcceptableValueRange<float>(0f, 1f)));

            _directionSharpness = Config.Bind(
                "3. Appearance",
                "Direction Sharpness",
                1.5f,
                new ConfigDescription(
                    "How tightly the light concentrates on the arc facing the item. 1.0 is the plain cosine live appears to use, higher narrows it and reads more clearly",
                    new AcceptableValueRange<float>(0.5f, 6f)));

            _convergeDistance = Config.Bind(
                "3. Appearance",
                "Converge Distance",
                2f,
                new ConfigDescription(
                    "Distance in metres at which all four arcs go fully lit, the on-top-of-it state. Keep this well under Trigger Distance or it washes the direction out",
                    new AcceptableValueRange<float>(0f, 15f)));

            _fadeInFraction = Config.Bind(
                "3. Appearance",
                "Fade In Fraction",
                0.35f,
                new ConfigDescription(
                    "Fraction of the trigger distance you must cross before the ring reaches full opacity",
                    new AcceptableValueRange<float>(0.05f, 1f)));

            _hideWhileInteracting = Config.Bind(
                "3. Appearance",
                "Hide While Interacting",
                true,
                "Hide the ring while the take/read prompt is up. The game does this to its own pointer, so leaving it on matches live");

            _fadeSpeed = Config.Bind(
                "3. Appearance",
                "Fade Speed",
                8f,
                new ConfigDescription(
                    "How quickly arcs brighten and dim. Higher is snappier",
                    new AcceptableValueRange<float>(1f, 30f)));

            Logger.LogInfo("Task Item Indicator loaded.");
        }

        private void Update()
        {
            // anything thrown here repeats every frame, so it never gets out
            try
            {
                Tick();
            }
            catch
            {
            }
        }

        private void Tick()
        {
            GameWorld gameWorld = Singleton<GameWorld>.Instance;
            Player player = gameWorld == null ? null : gameWorld.MainPlayer;

            if (gameWorld == null || player == null || !_modEnabled.Value)
            {
                LeaveRaid();
                return;
            }

            EnsureRing();

            if (Time.time >= _nextScan)
            {
                _nextScan = Time.time + _scanInterval.Value;

                if (Time.time >= _nextQuestRefresh)
                {
                    _nextQuestRefresh = Time.time + QuestRefreshInterval;
                    RefreshWanted(player);
                    LogSenseSpriteStateOnce();
                }

                FindNearestTaskItem(gameWorld, EyePosition(player), _triggerDistance.Value);
            }

            UpdateArcs(player);
        }

        /// <summary>
        /// Same test GameWorld.ManageQuestLoot runs to decide whether to spawn a quest item for you,
        /// rebuilt here because that one only runs once at raid start.
        /// </summary>
        private void RefreshWanted(Player player)
        {
            _wanted.Clear();

            QuestController questController = player.QuestController;
            if (questController?.Quests == null)
            {
                return;
            }

            foreach (Quest quest in questController.Quests)
            {
                if (quest.QuestStatus != EQuestStatus.Started)
                {
                    continue;
                }

                foreach (ConditionFindItem condition in quest.GetConditions<ConditionFindItem>(EQuestStatus.AvailableForFinish))
                {
                    if (quest.CompletedConditions.Contains(condition.id))
                    {
                        continue;
                    }

                    if (quest.ProgressCheckers.TryGetValue(condition, out ConditionProgressChecker checker) && checker.Test())
                    {
                        continue;
                    }

                    foreach (string target in condition.target)
                    {
                        _wanted.Add(target);
                    }
                }
            }
        }

        private void FindNearestTaskItem(GameWorld gameWorld, Vector3 from, float distance)
        {
            _hasTarget = false;

            List<IKillable> lootList = gameWorld.LootList;
            if (lootList == null || _wanted.Count == 0)
            {
                return;
            }

            float best = distance * distance;

            for (int i = 0; i < lootList.Count; i++)
            {
                LootItem loot = lootList[i] as LootItem;
                if (loot == null)
                {
                    continue;
                }

                // QuestItem is the "shows in the task items tab" flag - ordinary loot a quest happens
                // to ask for is deliberately not indicated
                Item item = loot.Item;
                if (item == null || !item.QuestItem || !_wanted.Contains(item.StringTemplateId))
                {
                    continue;
                }

                Vector3 position = loot.transform.position;
                float sqr = (position - from).sqrMagnitude;
                if (sqr <= best)
                {
                    best = sqr;
                    _targetPosition = position;
                    _targetDistance = Mathf.Sqrt(sqr);
                    _hasTarget = true;
                }
            }

            // separates "detection never fired" from "detected it and the ring still didn't draw"
            if (_hasTarget && !_loggedFirstTarget)
            {
                _loggedFirstTarget = true;
                Logger.LogInfo("Task item in range at " + _targetDistance.ToString("F1") + "m, ring on.");
            }
        }

        private void UpdateArcs(Player player)
        {
            float[] target = new float[4];

            if (_hasTarget && !InteractionPromptVisible())
            {
                // 0 = dead ahead, +90 = to your right, 180 = behind. Flattened, so looking up or down
                // at the item doesn't swing the ring around
                Vector3 toItem = _targetPosition - EyePosition(player);
                toItem.y = 0f;
                Vector3 forward = player.LookDirection;
                forward.y = 0f;

                float bearing = (toItem.sqrMagnitude > 0.0001f && forward.sqrMagnitude > 0.0001f)
                    ? Vector3.SignedAngle(forward, toItem, Vector3.up)
                    : 0f;

                float closeness = 1f - Mathf.Clamp01(_targetDistance / Mathf.Max(0.01f, _triggerDistance.Value));
                float opacity = Mathf.Clamp01(closeness / Mathf.Max(0.01f, _fadeInFraction.Value)) * _maxOpacity.Value;

                // the all-arcs-lit state is for standing on the item, so it keys off an absolute
                // distance rather than a fraction of the trigger radius - tie it to the radius and it
                // starts washing out the direction the moment you enter it. Fully uniform anywhere
                // inside the distance, easing in over the same span again outside it: the item sits on
                // a desk while Position is at your feet, so the distance never actually reaches zero
                // uniform needs BOTH close and facing it, or turning away inside the zone leaves you
                // with a blank ring exactly when you still haven't spotted the thing. Squared so it
                // only really lets go when you are looking near enough straight at it
                float band = Mathf.Max(0.01f, _convergeDistance.Value);
                float facing = Mathf.Max(0f, Mathf.Cos(bearing * Mathf.Deg2Rad));
                float converge = Mathf.Clamp01((band * 2f - _targetDistance) / band) * facing * facing;

                float unlit = _unlitLevel.Value;

                for (int i = 0; i < 4; i++)
                {
                    float delta = Mathf.Deg2Rad * Mathf.DeltaAngle(bearing, SegmentCentres[i]);
                    float aligned = Mathf.Pow(Mathf.Max(0f, Mathf.Cos(delta)), _directionSharpness.Value);
                    float lit = unlit + (1f - unlit) * aligned;
                    target[i] = opacity * Mathf.Clamp01(Mathf.Lerp(lit, 1f, converge));
                }
            }

            float step = Time.deltaTime * _fadeSpeed.Value;
            for (int i = 0; i < 4; i++)
            {
                _alpha[i] = Mathf.Lerp(_alpha[i], target[i], step);
                if (_arcs != null && _arcs[i] != null)
                {
                    _arcs[i].color = new Color(1f, 1f, 1f, _alpha[i]);
                }
            }
        }

        private ActionPanel ResolveActionPanel()
        {
            if (_actionPanel == null)
            {
                _actionPanel = FindObjectOfType<ActionPanel>();
            }

            return _actionPanel;
        }

        /// <summary>
        /// True while the game is offering an interaction - take, read, open. The client suppresses its
        /// own sense pointer the same way: ShowPointer only applies the sprite when no cursor is up.
        /// </summary>
        private bool InteractionPromptVisible()
        {
            if (!_hideWhileInteracting.Value)
            {
                return false;
            }

            ActionPanel panel = ResolveActionPanel();
            RectTransform buttons = panel == null ? null : panel._interactionButtonsContainer;
            return buttons != null && buttons.gameObject.activeInHierarchy;
        }

        /// <summary>
        /// Player.Position is the body bone, so an item on a desk keeps a vertical offset you can never
        /// walk out of. Measuring from the eye makes shelf-height and floor-height items behave alike.
        /// </summary>
        private static Vector3 EyePosition(Player player)
        {
            Transform camera = player.CameraPosition;
            return camera == null ? player.Position : camera.position;
        }

        private void EnsureRing()
        {
            bool sizeChanged = _builtForHeight != Screen.height
                               || !Mathf.Approximately(_builtForScale, _ringScale.Value);

            if (_canvas != null && _arcs != null && !sizeChanged)
            {
                return;
            }

            if (_canvas != null)
            {
                Destroy(_canvas.gameObject);
            }

            _builtForHeight = Screen.height;
            _builtForScale = _ringScale.Value;

            int outer = Mathf.Max(3, Mathf.RoundToInt(
                ReferenceOuterRadius * (Screen.height / ReferenceScreenHeight) * _ringScale.Value));
            int size = outer * 2;

            GameObject root = new GameObject("TaskItemIndicator");
            root.transform.SetParent(null);
            _canvas = root.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 50;

            _arcs = new Image[4];
            for (int i = 0; i < 4; i++)
            {
                Texture2D texture = BuildArcTexture(outer, SegmentCentres[i]);
                Sprite sprite = Sprite.Create(
                    texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));

                GameObject go = new GameObject("Arc" + i);
                go.transform.SetParent(root.transform, false);

                Image image = go.AddComponent<Image>();
                image.sprite = sprite;
                image.raycastTarget = false;
                image.color = new Color(1f, 1f, 1f, _alpha[i]);

                RectTransform rect = image.rectTransform;
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = Vector2.zero;
                rect.sizeDelta = new Vector2(size, size);

                _arcs[i] = image;
            }
        }

        /// <summary>One arc of the ring, supersampled, with the mid-bright / ends-dimmer taper live has.</summary>
        private static Texture2D BuildArcTexture(int outerRadius, float centreDegrees)
        {
            int size = outerRadius * 2;
            int hi = size * Supersample;
            float centre = hi / 2f - 0.5f;
            float ro = outerRadius * Supersample;
            float ri = outerRadius * InnerRadiusFraction * Supersample;

            float[] coverage = new float[size * size];

            for (int y = 0; y < hi; y++)
            {
                for (int x = 0; x < hi; x++)
                {
                    float dx = x - centre;
                    float dy = y - centre;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d > ro || d < ri)
                    {
                        continue;
                    }

                    // 0 deg = up, clockwise. +dy is up because Texture2D row 0 is the BOTTOM row -
                    // negating it here mirrors every arc vertically, which is invisible on a ring this
                    // symmetric and only shows once one arc lights on its own
                    float angle = Mathf.Repeat(Mathf.Atan2(dx, dy) * Mathf.Rad2Deg, 360f);
                    float off = Mathf.Abs(Mathf.DeltaAngle(angle, centreDegrees));
                    if (off > SegmentHalfWidth)
                    {
                        continue;
                    }

                    float taper = 1f - (1f - EndTaper) * (off / SegmentHalfWidth);
                    coverage[(y / Supersample) * size + (x / Supersample)] += taper;
                }
            }

            float samples = Supersample * Supersample;
            Color[] pixels = new Color[size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new Color(1f, 1f, 1f, Mathf.Clamp01(coverage[i] / samples));
            }

            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            texture.SetPixels(pixels);
            texture.Apply();
            return texture;
        }

        /// <summary>
        /// Records whether the client's own sense pointer was ever usable. It draws nothing in 4.1.2,
        /// which is why this mod renders its own ring - this line is the evidence for that.
        /// </summary>
        private void LogSenseSpriteStateOnce()
        {
            if (_loggedSenseSpriteState)
            {
                return;
            }

            ActionPanel panel = ResolveActionPanel();
            if (panel == null)
            {
                return;
            }

            _loggedSenseSpriteState = true;

            UIPointer pointer = panel._pointer;
            if (pointer == null)
            {
                Logger.LogInfo("ActionPanel found, _pointer is null.");
                return;
            }

            Logger.LogInfo(
                "ActionPanel sprites - Hover: " + (pointer.HoverSprite == null ? "null" : pointer.HoverSprite.name)
                + ", Unavailable: " + (pointer.UnavailableSprite == null ? "null" : pointer.UnavailableSprite.name)
                + ", Sense: " + (pointer.SenseSprite == null ? "null" : pointer.SenseSprite.name));
        }

        private void LeaveRaid()
        {
            if (_canvas != null)
            {
                Destroy(_canvas.gameObject);
                _canvas = null;
            }

            _arcs = null;
            _actionPanel = null;
            _builtForHeight = 0;
            _hasTarget = false;
            _loggedSenseSpriteState = false;
            _loggedFirstTarget = false;
            _nextQuestRefresh = 0f;
            _wanted.Clear();

            for (int i = 0; i < 4; i++)
            {
                _alpha[i] = 0f;
            }
        }
    }
}
