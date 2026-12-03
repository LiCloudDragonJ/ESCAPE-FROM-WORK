using System.Collections.Generic;
using EscapeFromWork.Gameplay;
using EscapeFromWork.LevelGen;
using EscapeFromWork.Rules;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EscapeFromWork.UI
{
    /// <summary>
    /// T4 四层战术迷雾地图（02 §5.5 + 06 §8.4）：
    /// 左侧 4 层楼层条仅标每层本端可用数量；楼梯/电梯/拉闸房无迷雾永久可见；
    /// 撤离点严格按 RunState.Visibility 揭示；开图不暂停。
    /// </summary>
    public sealed class GoldMapHud : MonoBehaviour
    {
        public const float PixelsPerMeter = 8f;

        public HandcraftedMapMetadata Metadata;
        public HandcraftedRaidRuntime Runtime;
        public RaidSession Session;
        public Transform Viewer;
        public float ViewRange = 22f;
        public float HudHeightFraction = 0.78f;

        MapFog[] _fogs;
        Texture2D[] _floorTextures;
        Texture2D[] _fogTextures;
        Texture2D _diamond;
        Camera _camera;
        float _tick;
        bool _open;
        bool _hidden;
        int _viewedFloor;

        public bool IsOpen => _open;
        public int ViewedFloor => _viewedFloor;

        void Start()
        {
            _hidden = Application.isBatchMode || HasCommandLineArg("-goldCapture") || HasCommandLineArg("-towerCapture");
            ResolveReferences();
            RebuildBuffers();
        }

        void OnDestroy()
        {
            ReleaseTextures();
        }

        public void ResolveReferences()
        {
            if (Metadata == null) Metadata = GetComponent<HandcraftedMapMetadata>() ?? FindObjectOfType<HandcraftedMapMetadata>();
            if (Runtime == null) Runtime = GetComponent<HandcraftedRaidRuntime>() ?? FindObjectOfType<HandcraftedRaidRuntime>();
            if (Session == null) Session = GetComponent<RaidSession>() ?? FindObjectOfType<RaidSession>();
            if (Viewer == null && Runtime != null) Viewer = Runtime.Player;
            if (Viewer == null)
            {
                FirstPersonController fps = FindObjectOfType<FirstPersonController>();
                if (fps != null) Viewer = fps.transform;
            }
            if (_camera == null && Viewer != null) _camera = Viewer.GetComponentInChildren<Camera>();
            if (_camera == null) _camera = Camera.main;
        }

        public void RebuildBuffers()
        {
            ReleaseTextures();
            if (Metadata == null || Metadata.FloorCount <= 0) return;

            int count = Metadata.FloorCount;
            _fogs = new MapFog[count];
            _floorTextures = new Texture2D[count];
            _fogTextures = new Texture2D[count];

            var boundsPlan = new FloorPlan
            {
                Bounds = new RectF(0f, 0f, Mathf.Max(1f, Metadata.Width), Mathf.Max(1f, Metadata.Depth))
            };

            for (int i = 0; i < count; i++)
            {
                _fogs[i] = new MapFog(boundsPlan);
                _fogTextures[i] = _fogs[i].BuildTexture();
                _floorTextures[i] = BuildFloorTexture(i);
            }
            _diamond = BuildDiamondTexture();
            _viewedFloor = CurrentPlayerFloor();
        }

        public MapFog GetFog(int floorIndex)
        {
            if (_fogs == null || floorIndex < 0 || floorIndex >= _fogs.Length) return null;
            return _fogs[floorIndex];
        }

        void Update()
        {
            if (_hidden) return;
            if (Metadata == null || _fogs == null)
            {
                ResolveReferences();
                if (Metadata != null && _fogs == null) RebuildBuffers();
                if (_fogs == null) return;
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.mKey.wasPressedThisFrame)
                {
                    _open = !_open;
                    if (_open) _viewedFloor = CurrentPlayerFloor();
                }
                if (keyboard.escapeKey.wasPressedThisFrame) _open = false;

                if (_open)
                {
                    if (keyboard.digit1Key.wasPressedThisFrame) _viewedFloor = 0;
                    else if (keyboard.digit2Key.wasPressedThisFrame && Metadata.FloorCount > 1) _viewedFloor = 1;
                    else if (keyboard.digit3Key.wasPressedThisFrame && Metadata.FloorCount > 2) _viewedFloor = 2;
                    else if (keyboard.digit4Key.wasPressedThisFrame && Metadata.FloorCount > 3) _viewedFloor = 3;
                }
            }

            if (Viewer == null) return;
            _tick += Time.unscaledDeltaTime;
            if (_tick < 0.15f) return;
            _tick = 0f;

            int floor = CurrentPlayerFloor();
            if (floor < 0 || floor >= _fogs.Length) return;

            Vector3 fwd3 = Viewer.forward;
            Vector2 fwd = new Vector2(fwd3.x, fwd3.z);
            if (fwd.sqrMagnitude < 0.0001f) fwd = Vector2.up;
            int changed = _fogs[floor].Mark(new Vector2(Viewer.position.x, Viewer.position.z), fwd, ViewRange, HalfFov());
            if (changed > 0) _fogs[floor].ApplyTexture(_fogTextures[floor]);
        }

        int CurrentPlayerFloor()
        {
            if (Runtime != null) return Mathf.Clamp(Runtime.ActiveFloor, 0, Mathf.Max(0, Metadata.FloorCount - 1));
            if (Metadata != null && Viewer != null) return Metadata.FloorIndexAtY(Viewer.position.y);
            return 0;
        }

        float HalfFov()
        {
            if (_camera == null) _camera = Camera.main;
            if (_camera == null) return 45f;
            float v = _camera.fieldOfView * 0.5f * Mathf.Deg2Rad;
            float h = Mathf.Atan(Mathf.Tan(v) * Mathf.Max(1f, _camera.aspect)) * Mathf.Rad2Deg;
            return Mathf.Clamp(h, 30f, 70f);
        }

        void OnGUI()
        {
            if (_hidden || !_open || Metadata == null || _floorTextures == null) return;

            int floor = Mathf.Clamp(_viewedFloor, 0, Metadata.FloorCount - 1);
            Texture2D floorTex = _floorTextures[floor];
            Texture2D fogTex = _fogTextures[floor];
            if (floorTex == null || fogTex == null) return;

            const float barWidth = 178f;
            const float gap = 14f;
            float panelH = Screen.height * HudHeightFraction;
            float panelW = panelH * (Metadata.Width / Mathf.Max(1f, Metadata.Depth));
            float maxMapW = Screen.width * 0.94f - barWidth - gap;
            if (panelW > maxMapW)
            {
                panelW = maxMapW;
                panelH = panelW * (Metadata.Depth / Mathf.Max(1f, Metadata.Width));
            }

            float totalW = barWidth + gap + panelW;
            float startX = (Screen.width - totalW) * 0.5f;
            float startY = (Screen.height - panelH) * 0.5f;

            GUI.color = new Color(0f, 0f, 0f, 0.62f);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = Color.white;

            DrawFloorBar(new Rect(startX, startY, barWidth, panelH), floor);

            Rect mapArea = new Rect(startX + barWidth + gap, startY, panelW, panelH);
            GUI.DrawTexture(mapArea, floorTex, ScaleMode.StretchToFill, false);
            GUI.DrawTexture(mapArea, fogTex, ScaleMode.StretchToFill, true);

            DrawStaticWayfinding(mapArea, floor);
            DrawExtractions(mapArea, floor);
            DrawPlayerMarker(mapArea, floor);
            DrawChrome(mapArea, floor);
        }

        void DrawFloorBar(Rect bar, int viewed)
        {
            GUI.Box(bar, GUIContent.none);
            GUIStyle head = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft
            };
            head.normal.textColor = new Color(0.92f, 0.94f, 0.98f);
            GUI.Label(new Rect(bar.x + 10f, bar.y + 8f, bar.width - 20f, 24f), "方舟大厦 · 4层切片", head);

            int playerFloor = CurrentPlayerFloor();
            float btnY = bar.y + 40f;
            float btnH = Mathf.Min(78f, (bar.height - 56f) / Mathf.Max(1, Metadata.FloorCount) - 6f);

            for (int i = Metadata.FloorCount - 1; i >= 0; i--)
            {
                int slot = Metadata.FloorCount - 1 - i;
                Rect r = new Rect(bar.x + 8f, btnY + slot * (btnH + 6f), bar.width - 16f, btnH);

                Color bg = i == viewed
                    ? new Color(0.22f, 0.36f, 0.52f, 0.92f)
                    : i == playerFloor
                        ? new Color(0.14f, 0.24f, 0.22f, 0.85f)
                        : new Color(0.11f, 0.13f, 0.16f, 0.82f);
                GUI.color = bg;
                GUI.DrawTexture(r, Texture2D.whiteTexture);
                GUI.color = Color.white;

                if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                {
                    _viewedFloor = i;
                }

                string title = string.Format("{0}  {1}", Metadata.FloorLabel(i), i == playerFloor ? "[当前]" : "");
                string status = FloorExtractionSummary(i);

                var titleStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 14,
                    fontStyle = FontStyle.Bold
                };
                titleStyle.normal.textColor = i == viewed ? Color.white : new Color(0.84f, 0.88f, 0.93f);
                GUI.Label(new Rect(r.x + 8f, r.y + 6f, r.width - 16f, 20f), title, titleStyle);

                var subStyle = new GUIStyle(GUI.skin.label) { fontSize = 11 };
                subStyle.normal.textColor = new Color(0.68f, 0.75f, 0.82f);
                GUI.Label(new Rect(r.x + 8f, r.y + 26f, r.width - 16f, 18f), Metadata.FloorTheme(i), subStyle);
                GUI.Label(new Rect(r.x + 8f, r.y + 44f, r.width - 16f, 18f), status, subStyle);
            }
        }

        string FloorExtractionSummary(int floorIndex)
        {
            RunState run = Session != null ? Session.Run : null;
            SpawnSide side = Runtime != null ? Runtime.LocalSide : (Session != null ? Session.LocalSide : SpawnSide.Bottom);
            int owned = 0;
            int usable = 0;
            for (int i = 0; i < Metadata.Extractions.Count; i++)
            {
                MapExtractionRecord e = Metadata.Extractions[i];
                if (e.FloorIndex != floorIndex || e.Owner != side) continue;
                owned++;
                if (run != null && run.Availability(e.Id) == ExtractionAvailability.Usable) usable++;
            }
            if (owned == 0) return "本端撤离：无";
            return usable > 0
                ? string.Format("● 本端可用：{0} 点", usable)
                : string.Format("○ 本端待解锁：{0} 点", owned);
        }

        void DrawStaticWayfinding(Rect area, int floorIndex)
        {
            var tagStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };

            // 楼梯永久可见（无迷雾）
            tagStyle.normal.textColor = new Color(0.70f, 0.90f, 1.0f);
            for (int i = 0; i < Metadata.Stairs.Count; i++)
            {
                MapStairRecord s = Metadata.Stairs[i];
                if (s.FromFloor != floorIndex && s.ToFloor != floorIndex) continue;
                Vector2 p = ToScreen(area, s.Footprint.center);
                string arrow = s.FromFloor == floorIndex ? "↑楼梯" : "↓楼梯";
                GUI.Label(new Rect(p.x - 28f, p.y - 10f, 56f, 20f), arrow, tagStyle);
            }

            // 电梯永久可见（无迷雾）
            for (int i = 0; i < Metadata.ElevatorStops.Count; i++)
            {
                MapElevatorStop el = Metadata.ElevatorStops[i];
                if (el.FloorIndex != floorIndex) continue;
                Vector2 p = ToScreen(area, new Vector2(el.Center.x, el.Center.z));
                tagStyle.normal.textColor = new Color(0.55f, 0.95f, 0.85f);
                GUI.Label(new Rect(p.x - 24f, p.y - 10f, 48f, 20f), "电梯", tagStyle);
            }

            // 拉闸房永久可见（无迷雾）
            RunState run = Session != null ? Session.Run : null;
            for (int i = 0; i < Metadata.Gates.Count; i++)
            {
                MapGateRecord g = Metadata.Gates[i];
                if (g.FloorIndex != floorIndex) continue;
                Vector2 p = ToScreen(area, new Vector2(g.Position.x, g.Position.z));
                bool pulled = run != null && run.IsGatePulled(g.Id);
                float size = 14f;
                GUI.color = pulled ? new Color(0.32f, 0.90f, 0.56f, 1f) : new Color(0.30f, 0.80f, 1f, 1f);
                GUI.DrawTexture(new Rect(p.x - size * 0.5f, p.y - size * 0.5f, size, size), _diamond, ScaleMode.StretchToFill, true);
                GUI.color = Color.white;

                tagStyle.normal.textColor = pulled ? new Color(0.45f, 0.95f, 0.62f) : new Color(0.45f, 0.86f, 1f);
                string text = pulled ? "拉闸房[已通电]" : "拉闸房";
                GUI.Label(new Rect(p.x - 52f, p.y + 8f, 104f, 18f), text, tagStyle);
            }
        }

        void DrawExtractions(Rect area, int floorIndex)
        {
            RunState run = Session != null ? Session.Run : null;
            var label = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleLeft
            };

            for (int i = 0; i < Metadata.Extractions.Count; i++)
            {
                MapExtractionRecord e = Metadata.Extractions[i];
                if (e.FloorIndex != floorIndex) continue;

                ExtractionVisibility vis = run != null
                    ? run.Visibility(e.Id)
                    : ExtractionVisibility.Hidden;
                if (vis == ExtractionVisibility.Hidden) continue;

                Vector2 p = ToScreen(area, new Vector2(e.Position.x, e.Position.z));
                float size = Mathf.Clamp(area.height * 0.026f, 11f, 20f);
                bool usable = vis == ExtractionVisibility.VisibleUsable;

                GUI.color = usable ? new Color(0.98f, 0.76f, 0.28f, 1f) : new Color(0.75f, 0.28f, 0.28f, 0.9f);
                GUI.DrawTexture(new Rect(p.x - size * 0.5f, p.y - size * 0.5f, size, size), _diamond, ScaleMode.StretchToFill, true);
                GUI.color = Color.white;

                label.normal.textColor = usable ? new Color(0.98f, 0.82f, 0.40f) : new Color(0.84f, 0.45f, 0.45f);
                string text = usable
                    ? string.Format("{0} ({1:0}s)", e.Label, e.ChannelSeconds)
                    : "对端撤离(不可用)";
                GUI.Label(new Rect(p.x + size * 0.7f, p.y - 10f, 170f, 22f), text, label);
            }
        }

        void DrawPlayerMarker(Rect area, int floorIndex)
        {
            if (Viewer == null || floorIndex != CurrentPlayerFloor()) return;
            Vector2 p = ToScreen(area, new Vector2(Viewer.position.x, Viewer.position.z));
            GUI.color = new Color(0.30f, 0.96f, 0.62f, 1f);
            GUI.DrawTexture(new Rect(p.x - 5f, p.y - 5f, 10f, 10f), _diamond, ScaleMode.StretchToFill, true);
            Vector3 fwd = Viewer.forward;
            Vector2 tip = ToScreen(area, new Vector2(Viewer.position.x + fwd.x * 3.5f, Viewer.position.z + fwd.z * 3.5f));
            GUI.DrawTexture(new Rect(tip.x - 2.5f, tip.y - 2.5f, 5f, 5f), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        void DrawChrome(Rect area, int floorIndex)
        {
            var title = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16,
                fontStyle = FontStyle.Bold
            };
            title.normal.textColor = new Color(0.94f, 0.96f, 0.99f);
            float explored = _fogs != null && floorIndex < _fogs.Length ? _fogs[floorIndex].ExploredRatio * 100f : 0f;
            string head = string.Format("{0} · {1} · 本层探索 {2:0}%",
                Metadata.FloorLabel(floorIndex), Metadata.FloorTheme(floorIndex), explored);
            GUI.Label(new Rect(area.x + 4f, area.y - 26f, area.width, 24f), head, title);

            var small = new GUIStyle(GUI.skin.label) { fontSize = 12 };
            small.normal.textColor = new Color(0.68f, 0.73f, 0.80f);
            GUI.Label(new Rect(area.x + 4f, area.y + area.height + 6f, area.width, 20f),
                "M 关闭 · 1–4 切层 · 不暂停 · 楼梯/电梯/拉闸房常显 · 远层点到层标出 · 近层点拉闸后揭示",
                small);
        }

        Vector2 ToScreen(Rect area, Vector2 mapPoint)
        {
            float u = Mathf.InverseLerp(0f, Mathf.Max(1f, Metadata.Width), mapPoint.x);
            float v = Mathf.InverseLerp(0f, Mathf.Max(1f, Metadata.Depth), mapPoint.y);
            return new Vector2(area.x + u * area.width, area.y + (1f - v) * area.height);
        }

        Texture2D BuildFloorTexture(int floorIndex)
        {
            int w = Mathf.Max(16, Mathf.CeilToInt(Metadata.Width * PixelsPerMeter));
            int h = Mathf.Max(16, Mathf.CeilToInt(Metadata.Depth * PixelsPerMeter));
            var px = new Color32[w * h];
            var bg = new Color32(12, 14, 18, 255);
            for (int i = 0; i < px.Length; i++) px[i] = bg;

            var corridorFill = new Color32(38, 44, 52, 255);
            var wallColor = new Color32(132, 142, 156, 255);
            var doorColor = new Color32(220, 182, 92, 255);

            for (int i = 0; i < Metadata.Corridors.Count; i++)
            {
                MapCorridorRecord c = Metadata.Corridors[i];
                if (c.FloorIndex != floorIndex) continue;
                FillRect(px, w, h, c.Rect, corridorFill);
                OutlineRect(px, w, h, c.Rect, new Color32(84, 92, 104, 255));
            }

            for (int i = 0; i < Metadata.Rooms.Count; i++)
            {
                MapRoomRecord r = Metadata.Rooms[i];
                if (r.FloorIndex != floorIndex) continue;
                Color32 fill = RoomFillColor(r);
                FillRect(px, w, h, r.Rect, fill);
                OutlineRect(px, w, h, r.Rect, wallColor);
                if (r.WallDoors != null)
                {
                    for (int d = 0; d < r.WallDoors.Count; d++)
                    {
                        DrawDot(px, w, h, r.WallDoors[d].Center, doorColor, 3);
                    }
                }
            }

            for (int i = 0; i < Metadata.Voids.Count; i++)
            {
                MapVoidRecord v = Metadata.Voids[i];
                if (v.FloorIndex != floorIndex) continue;
                FillRect(px, w, h, v.Rect, new Color32(8, 10, 13, 255));
                OutlineRect(px, w, h, v.Rect, new Color32(78, 128, 160, 255));
            }

            for (int i = 0; i < Metadata.Stairs.Count; i++)
            {
                MapStairRecord s = Metadata.Stairs[i];
                if (s.FromFloor != floorIndex && s.ToFloor != floorIndex) continue;
                FillRect(px, w, h, s.Footprint, new Color32(28, 44, 58, 255));
                OutlineRect(px, w, h, s.Footprint, new Color32(118, 178, 214, 255));
                for (float z = s.Footprint.yMin + 0.7f; z < s.Footprint.yMax - 0.5f; z += 0.9f)
                {
                    FillRaw(px, w, h, s.Footprint.xMin + 0.4f, z, s.Footprint.xMax - 0.4f, z + 0.25f, new Color32(72, 118, 148, 255));
                }
            }

            for (int i = 0; i < Metadata.ElevatorStops.Count; i++)
            {
                MapElevatorStop el = Metadata.ElevatorStops[i];
                if (el.FloorIndex != floorIndex) continue;
                FillRect(px, w, h, el.CabinBounds, new Color32(22, 48, 46, 255));
                OutlineRect(px, w, h, el.CabinBounds, new Color32(92, 210, 186, 255));
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "GoldMap_" + floorIndex,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            tex.SetPixels32(px);
            tex.Apply(false);
            return tex;
        }

        static Color32 RoomFillColor(MapRoomRecord r)
        {
            if (r.IsGateRoom) return new Color32(34, 62, 82, 255);
            if (r.IsAtrium) return new Color32(34, 54, 66, 255);
            if (r.FloorIndex == 0) return new Color32(46, 52, 58, 255);
            if (r.FloorIndex == 1) return new Color32(44, 58, 76, 255);
            if (r.FloorIndex == 2) return new Color32(38, 62, 64, 255);
            return new Color32(68, 58, 46, 255);
        }

        static void FillRect(Color32[] px, int w, int h, Rect r, Color32 c)
        {
            FillRaw(px, w, h, r.xMin, r.yMin, r.xMax, r.yMax, c);
        }

        static void OutlineRect(Color32[] px, int w, int h, Rect r, Color32 c)
        {
            const float t = 0.28f;
            FillRaw(px, w, h, r.xMin, r.yMin, r.xMax, r.yMin + t, c);
            FillRaw(px, w, h, r.xMin, r.yMax - t, r.xMax, r.yMax, c);
            FillRaw(px, w, h, r.xMin, r.yMin, r.xMin + t, r.yMax, c);
            FillRaw(px, w, h, r.xMax - t, r.yMin, r.xMax, r.yMax, c);
        }

        static void FillRaw(Color32[] px, int w, int h, float x0, float y0, float x1, float y1, Color32 c)
        {
            int ix0 = Mathf.Clamp(Mathf.FloorToInt(x0 * PixelsPerMeter), 0, w);
            int ix1 = Mathf.Clamp(Mathf.CeilToInt(x1 * PixelsPerMeter), 0, w);
            int iy0 = Mathf.Clamp(Mathf.FloorToInt(y0 * PixelsPerMeter), 0, h);
            int iy1 = Mathf.Clamp(Mathf.CeilToInt(y1 * PixelsPerMeter), 0, h);
            for (int y = iy0; y < iy1; y++)
            {
                int row = y * w;
                for (int x = ix0; x < ix1; x++) px[row + x] = c;
            }
        }

        static void DrawDot(Color32[] px, int w, int h, Vector2 p, Color32 c, int radius)
        {
            int cx = Mathf.RoundToInt(p.x * PixelsPerMeter);
            int cy = Mathf.RoundToInt(p.y * PixelsPerMeter);
            for (int y = cy - radius; y <= cy + radius; y++)
            {
                if (y < 0 || y >= h) continue;
                for (int x = cx - radius; x <= cx + radius; x++)
                {
                    if (x < 0 || x >= w) continue;
                    px[y * w + x] = c;
                }
            }
        }

        static Texture2D BuildDiamondTexture()
        {
            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "GoldMapDiamond",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var px = new Color32[size * size];
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Abs(x + 0.5f - half) + Mathf.Abs(y + 0.5f - half);
                    bool inside = d <= half - 2f;
                    bool ring = d > half - 5f && d <= half - 1f;
                    px[y * size + x] = inside ? new Color32(255, 255, 255, 255)
                        : ring ? new Color32(20, 16, 8, 220) : new Color32(0, 0, 0, 0);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false);
            return tex;
        }

        void ReleaseTextures()
        {
            if (_floorTextures != null)
            {
                for (int i = 0; i < _floorTextures.Length; i++)
                {
                    if (_floorTextures[i] != null) DestroyImmediateOrRuntime(_floorTextures[i]);
                }
                _floorTextures = null;
            }
            if (_fogTextures != null)
            {
                for (int i = 0; i < _fogTextures.Length; i++)
                {
                    if (_fogTextures[i] != null) DestroyImmediateOrRuntime(_fogTextures[i]);
                }
                _fogTextures = null;
            }
            if (_diamond != null)
            {
                DestroyImmediateOrRuntime(_diamond);
                _diamond = null;
            }
            _fogs = null;
        }

        static void DestroyImmediateOrRuntime(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        static bool HasCommandLineArg(string flag)
        {
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, System.StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
