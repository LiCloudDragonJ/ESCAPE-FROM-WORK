using System.Collections.Generic;
using System.IO;
using EscapeFromWork.Gameplay;
using EscapeFromWork.LevelGen;
using EscapeFromWork.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EscapeFromWork.EditorTools
{
    /// <summary>
    /// 从 GoldMap01Blueprint 建造并保存固定 4 层黄金标准地图场景：GoldMap01.unity。
    /// 菜单：Escape From Work / GoldMap / Build GoldMap01 Scene。
    /// </summary>
    public static class GoldMap01Builder
    {
        public const string ScenePath = "Assets/_Project/Scenes/GoldMap01.unity";
        const string GoldMatDir = "Assets/_Project/Materials/GoldMap";
        const string ArtMatDir = "Assets/_Project/Materials/Art";
        const string PropPrefabDir = "Assets/_Project/Prefabs/Props";

        [MenuItem("Escape From Work/GoldMap/Build GoldMap01 Scene")]
        public static Scene Build()
        {
            MaterialArtLibrary.BuildAll();
            Dictionary<string, Material> materials = BuildMaterialLookup();

            GoldMap01Blueprint bp = GoldMap01Blueprint.Build();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.40f, 0.42f, 0.45f, 1f);
            RenderSettings.skybox = null;
            RenderSettings.fog = false;

            var buildingRoot = new GameObject("GoldMap01_Architecture");
            Transform[] floorRoots = BuildFloorsGeometry(bp, buildingRoot.transform, materials);
            BuildStairsGeometry(bp, floorRoots, materials);
            BuildPropsInstances(bp, floorRoots);
            BuildSignageQuads(bp, floorRoots);
            BuildLights(bp, floorRoots);

            GameObject player = BuildPlayer();

            var raidRoot = new GameObject("RaidRoot");
            HandcraftedMapMetadata meta = raidRoot.AddComponent<HandcraftedMapMetadata>();
            bp.ApplyMetadata(meta);

            HandcraftedRaidRuntime runtime = raidRoot.AddComponent<HandcraftedRaidRuntime>();
            runtime.Metadata = meta;
            runtime.Player = player.transform;
            runtime.LocalSide = EscapeFromWork.Rules.SpawnSide.Bottom;
            runtime.SpawnIndex = 0;
            runtime.Seed = 101;
            runtime.ElevatorRequiresCard = false;

            RaidSession session = raidRoot.AddComponent<RaidSession>();
            session.LocalSide = EscapeFromWork.Rules.SpawnSide.Bottom;

            RaidHud raidHud = raidRoot.AddComponent<RaidHud>();
            raidHud.Session = session;

            GoldMapHud mapHud = raidRoot.AddComponent<GoldMapHud>();
            mapHud.Metadata = meta;
            mapHud.Runtime = runtime;
            mapHud.Session = session;
            mapHud.Viewer = player.transform;

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            RegisterSceneInBuildSettings(ScenePath);
            AssetDatabase.SaveAssets();

            Debug.Log(string.Format(
                "[GoldMap] Built {0} -> rooms={1} corridors={2} stairs={3} props={4} anchors={5} area={6:0}sqm",
                ScenePath, bp.Rooms.Count, bp.Corridors.Count, bp.Stairs.Count,
                bp.Props.Count, bp.ContainerAnchors.Count, bp.PlayableAreaSqm));
            return scene;
        }

        [MenuItem("Escape From Work/GoldMap/Build GoldMap01 Windows Player")]
        public static void BuildPlayerExecutable()
        {
            Build();
            string[] scenes = { ScenePath };
            string output = "Builds/Windows/EFW_GoldMap01.exe";
            Directory.CreateDirectory("Builds/Windows");
            BuildPipeline.BuildPlayer(scenes, output, BuildTarget.StandaloneWindows64, BuildOptions.None);
            Debug.Log("[GoldMap] player built -> " + output);
        }

        static GameObject BuildPlayer()
        {
            var player = new GameObject("Player");
            player.transform.position = new Vector3(4f, 0.05f, 6f);

            CharacterController body = player.AddComponent<CharacterController>();
            body.height = 1.8f;
            body.radius = 0.32f;
            body.center = new Vector3(0f, 0.9f, 0f);
            body.slopeLimit = 50f;
            body.stepOffset = 0.42f;
            body.skinWidth = 0.02f;

            FirstPersonController fps = player.AddComponent<FirstPersonController>();
            player.AddComponent<HitscanWeapon>();
            player.AddComponent<PerfHud>();

            var rig = new GameObject("PlayerCamera");
            rig.transform.SetParent(player.transform, false);
            rig.transform.localPosition = new Vector3(0f, fps.standEye, 0f);
            Camera camera = rig.AddComponent<Camera>();
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 240f;
            camera.fieldOfView = 78f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.05f, 0.06f, 0.07f, 1f);
            camera.tag = "MainCamera";
            rig.AddComponent<AudioListener>();
            fps.cameraRig = rig.transform;
            fps.BindCamera(rig.transform);
            return player;
        }

        static Transform[] BuildFloorsGeometry(GoldMap01Blueprint bp, Transform root, Dictionary<string, Material> materials)
        {
            var floorRoots = new Transform[GoldMap01Blueprint.Floors];
            for (int f = 0; f < GoldMap01Blueprint.Floors; f++)
            {
                var fg = new GameObject("Floor_" + (25 + f) + "F");
                fg.transform.SetParent(root, false);
                floorRoots[f] = fg.transform;
            }

            // key: (floorIndex, materialKey, hasCollider, castShadows)
            var buckets = new Dictionary<string, MeshBucket>();

            for (int i = 0; i < bp.Slabs.Count; i++)
            {
                GoldMap01Blueprint.SlabDef slab = bp.Slabs[i];
                List<Rect> rects = SubdivideExcluding(slab.Area, slab.Cutouts);
                float h = Mathf.Max(0.01f, slab.TopY - slab.BottomY);
                float cy = (slab.BottomY + slab.TopY) * 0.5f;
                string tag = !string.IsNullOrEmpty(slab.CustomTag)
                    ? slab.CustomTag
                    : (slab.MaterialKey == "Ceiling" ? "Ceiling" : (slab.HasCollider ? "Structure" : "Finish"));
                MeshBucket bucket = GetBucket(buckets, slab.FloorIndex, tag, slab.MaterialKey, slab.HasCollider, slab.CastShadows);
                for (int r = 0; r < rects.Count; r++)
                {
                    Rect rect = rects[r];
                    bucket.Accum.AddBox(new Vector3(rect.center.x, cy, rect.center.y), new Vector3(rect.width, h, rect.height));
                }
            }

            for (int i = 0; i < bp.Walls.Count; i++)
            {
                GoldMap01Blueprint.WallDef wall = bp.Walls[i];
                EmitWallToBuckets(wall, buckets);
            }

            for (int i = 0; i < bp.ExtraBoxes.Count; i++)
            {
                GoldMap01Blueprint.ArchBoxDef box = bp.ExtraBoxes[i];
                string tag = box.MaterialKey.StartsWith("LightPanel") ? "LightPanel" : "Detail";
                MeshBucket bucket = GetBucket(buckets, box.FloorIndex, tag, box.MaterialKey, box.HasCollider, box.CastShadows);
                bucket.Accum.AddBox(box.Center, box.Size);
            }

            foreach (KeyValuePair<string, MeshBucket> pair in buckets)
            {
                MeshBucket b = pair.Value;
                if (b.Accum.Vertices.Count == 0) continue;

                var go = new GameObject(b.Tag + "_" + b.MaterialKey);
                go.transform.SetParent(floorRoots[Mathf.Clamp(b.FloorIndex, 0, floorRoots.Length - 1)], false);
                go.isStatic = true;

                Mesh mesh = b.Accum.ToMesh(go.name);
                MeshFilter mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;

                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = ResolveMaterial(materials, b.MaterialKey);
                mr.shadowCastingMode = b.CastShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;

                if (b.HasCollider)
                {
                    MeshCollider mc = go.AddComponent<MeshCollider>();
                    mc.sharedMesh = mesh;
                }
            }
            return floorRoots;
        }

        static void EmitWallToBuckets(GoldMap01Blueprint.WallDef wall, Dictionary<string, MeshBucket> buckets)
        {
            Vector2 delta = wall.End - wall.Start;
            float len = delta.magnitude;
            if (len < 0.05f) return;
            Vector2 dir = delta / len;
            float yaw = Mathf.Atan2(-dir.y, dir.x);

            var openings = new List<GoldMap01Blueprint.WallOpening>(wall.Openings);
            openings.Sort((a, b) => a.OffsetFromStart.CompareTo(b.OffsetFromStart));

            MeshBucket solidBucket = GetBucket(buckets, wall.FloorIndex, "Walls", wall.MaterialKey, true, true);
            MeshBucket glassBucket = GetBucket(buckets, wall.FloorIndex, "Glass", "GlassPartition", true, false);

            float cursor = 0f;
            for (int i = 0; i < openings.Count; i++)
            {
                GoldMap01Blueprint.WallOpening o = openings[i];
                float oStart = Mathf.Clamp(o.OffsetFromStart - o.Width * 0.5f, cursor, len);
                float oEnd = Mathf.Clamp(o.OffsetFromStart + o.Width * 0.5f, oStart, len);

                if (oStart - cursor > 0.03f)
                {
                    AddWallBox(solidBucket.Accum, wall.Start, dir, yaw, cursor, oStart, wall.BottomY, wall.Height, wall.Thickness);
                }

                float oLen = oEnd - oStart;
                if (oLen > 0.03f)
                {
                    if (o.SillHeight > 0.02f)
                    {
                        AddWallBox(solidBucket.Accum, wall.Start, dir, yaw, oStart, oEnd, wall.BottomY, o.SillHeight, wall.Thickness);
                    }
                    float oTop = o.SillHeight + o.Height;
                    if (wall.Height - oTop > 0.02f)
                    {
                        AddWallBox(solidBucket.Accum, wall.Start, dir, yaw, oStart, oEnd, wall.BottomY + oTop, wall.Height - oTop, wall.Thickness);
                    }
                    if (o.IsGlass)
                    {
                        AddWallBox(glassBucket.Accum, wall.Start, dir, yaw, oStart, oEnd, wall.BottomY + o.SillHeight, o.Height, 0.06f);
                    }
                }
                cursor = oEnd;
            }

            if (len - cursor > 0.03f)
            {
                AddWallBox(solidBucket.Accum, wall.Start, dir, yaw, cursor, len, wall.BottomY, wall.Height, wall.Thickness);
            }
        }

        static void AddWallBox(
            FloorGeometry.MeshAccum accum,
            Vector2 start,
            Vector2 dir,
            float yaw,
            float t0,
            float t1,
            float bottomY,
            float height,
            float thickness)
        {
            float segLen = t1 - t0;
            if (segLen <= 0.01f || height <= 0.01f) return;
            Vector2 mid = start + dir * ((t0 + t1) * 0.5f);
            accum.AddBoxRotated(new Vector3(mid.x, bottomY + height * 0.5f, mid.y), new Vector3(segLen, height, thickness), yaw);
        }

        static Transform GetFloorChildFolder(Transform[] floorRoots, int floorIndex, string folderName)
        {
            Transform floorRoot = floorRoots[Mathf.Clamp(floorIndex, 0, floorRoots.Length - 1)];
            Transform existing = floorRoot.Find(folderName);
            if (existing != null) return existing;
            var go = new GameObject(folderName);
            go.transform.SetParent(floorRoot, false);
            return go.transform;
        }

        static void BuildStairsGeometry(GoldMap01Blueprint bp, Transform[] floorRoots, Dictionary<string, Material> materials)
        {
            Material stairMat = ResolveMaterial(materials, "RubberStair");
            Material railMat = ResolveMaterial(materials, "AtriumRailing");

            for (int i = 0; i < bp.StairBuilds.Count; i++)
            {
                GoldMap01Blueprint.StairBuildDef sb = bp.StairBuilds[i];
                Rect fp = sb.Record.Footprint;
                Transform stairsParent = GetFloorChildFolder(floorRoots, sb.Record.FromFloor, "Stairs");
                var stairGo = new GameObject(sb.Record.Id);
                stairGo.transform.SetParent(stairsParent, false);

                var stepAccum = new FloorGeometry.MeshAccum();
                var railAccum = new FloorGeometry.MeshAccum();

                float runWidth = (fp.width - 0.50f) * 0.5f; // ~1.95m 每跑净宽
                float westX = fp.xMin + 0.15f + runWidth * 0.5f;
                float eastX = fp.xMax - 0.15f - runWidth * 0.5f;
                float zStart = fp.yMin + sb.VestibuleDepth;
                float zMid = zStart + sb.RunLength;

                // 第 1 跑（西半侧，向 +Z 上升 y0 -> y0 + 2.1）
                for (int s = 0; s < sb.StepsPerRun; s++)
                {
                    float top = sb.BottomY + (s + 1) * sb.StepRise;
                    float z = zStart + (s + 0.5f) * sb.StepTread;
                    stepAccum.AddBox(new Vector3(westX, top - sb.StepRise * 0.5f, z), new Vector3(runWidth, sb.StepRise, sb.StepTread));
                }
                // 第 2 跑（东半侧，向 -Z 上升 y0 + 2.1 -> y1）
                float midY = sb.BottomY + sb.StepsPerRun * sb.StepRise;
                for (int s = 0; s < sb.StepsPerRun; s++)
                {
                    float top = midY + (s + 1) * sb.StepRise;
                    float z = zMid - (s + 0.5f) * sb.StepTread;
                    stepAccum.AddBox(new Vector3(eastX, top - sb.StepRise * 0.5f, z), new Vector3(runWidth, sb.StepRise, sb.StepTread));
                }

                // 两跑之间扶手栏杆
                float midSlopeRad = sb.Record.SlopeDegrees * Mathf.Deg2Rad;
                railAccum.AddBox(new Vector3(fp.center.x, midY + 0.55f, zMid + sb.MidLandingDepth * 0.5f),
                    new Vector3(0.10f, 1.1f, sb.MidLandingDepth));

                var visualGo = new GameObject("VisualSteps");
                visualGo.transform.SetParent(stairGo.transform, false);
                visualGo.isStatic = true;
                Mesh stepMesh = stepAccum.ToMesh(sb.Record.Id + "_Steps");
                visualGo.AddComponent<MeshFilter>().sharedMesh = stepMesh;
                visualGo.AddComponent<MeshRenderer>().sharedMaterial = stairMat;

                var railGo = new GameObject("Handrail");
                railGo.transform.SetParent(stairGo.transform, false);
                railGo.isStatic = true;
                Mesh railMesh = railAccum.ToMesh(sb.Record.Id + "_Rail");
                railGo.AddComponent<MeshFilter>().sharedMesh = railMesh;
                railGo.AddComponent<MeshRenderer>().sharedMaterial = railMat;
                railGo.AddComponent<MeshCollider>().sharedMesh = railMesh;

                // 光滑斜坡碰撞体（CharacterController 上下楼丝滑无顿挫）
                float slopeLen = Mathf.Sqrt(sb.RunLength * sb.RunLength + (sb.StepsPerRun * sb.StepRise) * (sb.StepsPerRun * sb.StepRise));
                AddSlopeCollider(stairGo.transform, "Ramp_Run1",
                    new Vector3(westX, sb.BottomY + (sb.StepsPerRun * sb.StepRise) * 0.5f - 0.12f, (zStart + zMid) * 0.5f),
                    new Vector3(runWidth, 0.24f, slopeLen),
                    -sb.Record.SlopeDegrees);
                AddSlopeCollider(stairGo.transform, "Ramp_Run2",
                    new Vector3(eastX, midY + (sb.StepsPerRun * sb.StepRise) * 0.5f - 0.12f, (zStart + zMid) * 0.5f),
                    new Vector3(runWidth, 0.24f, slopeLen),
                    sb.Record.SlopeDegrees);
                // 保持 unused 局部消警告
                _ = midSlopeRad;
            }
        }

        static void AddSlopeCollider(Transform parent, string name, Vector3 center, Vector3 size, float pitchDegrees)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localRotation = Quaternion.Euler(pitchDegrees, 0f, 0f);
            BoxCollider bc = go.AddComponent<BoxCollider>();
            bc.size = size;
        }

        static void BuildPropsInstances(GoldMap01Blueprint bp, Transform[] floorRoots)
        {
            var cache = new Dictionary<string, GameObject>();

            for (int i = 0; i < bp.Props.Count; i++)
            {
                GoldMap01Blueprint.PropDef p = bp.Props[i];
                if (!cache.TryGetValue(p.PrefabId, out GameObject prefab))
                {
                    string path = PropPrefabDir + "/" + p.PrefabId + ".prefab";
                    prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    cache[p.PrefabId] = prefab;
                    if (prefab == null)
                    {
                        Debug.LogError("[GoldMap] Missing prop prefab: " + path);
                    }
                }
                if (prefab == null) continue;

                Transform propsParent = GetFloorChildFolder(floorRoots, p.FloorIndex, "Props");
                GameObject instance = PrefabUtility.InstantiatePrefab(prefab, propsParent) as GameObject;
                if (instance == null) continue;
                instance.name = string.Format("F{0}_{1}_{2}", p.FloorIndex + 1, p.PrefabId, i);
                instance.transform.position = p.Position;
                instance.transform.rotation = Quaternion.Euler(0f, p.Yaw, 0f);
            }
        }

        static void BuildSignageQuads(GoldMap01Blueprint bp, Transform[] floorRoots)
        {
            if (bp.Signs.Count == 0) return;

            const int cols = 4;
            const int rows = 8;
            const int cellW = 256;
            const int cellH = 128;
            int atlasW = cols * cellW;
            int atlasH = rows * cellH;
            var pixels = new Color32[atlasW * atlasH];

            for (int i = 0; i < bp.Signs.Count && i < cols * rows; i++)
            {
                int col = i % cols;
                int row = i / cols;
                int x0 = col * cellW;
                int y0 = row * cellH;
                GoldMap01Blueprint.SignDef s = bp.Signs[i];
                RenderSignCell(pixels, atlasW, x0, y0, cellW, cellH, s.Title, s.Subtitle, s.Background, s.Foreground);
            }

            Directory.CreateDirectory(GoldMatDir);
            string atlasPath = GoldMatDir + "/GoldMap01_SignAtlas.asset";
            Texture2D atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(atlasPath);
            if (atlas == null)
            {
                atlas = new Texture2D(atlasW, atlasH, TextureFormat.RGBA32, false);
                AssetDatabase.CreateAsset(atlas, atlasPath);
            }
            else if (atlas.width != atlasW || atlas.height != atlasH)
            {
                atlas.Reinitialize(atlasW, atlasH, TextureFormat.RGBA32, false);
            }
            atlas.wrapMode = TextureWrapMode.Clamp;
            atlas.filterMode = FilterMode.Point;
            atlas.SetPixels32(pixels);
            atlas.Apply(false, false);
            EditorUtility.SetDirty(atlas);

            Shader signShader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture");
            string matPath = GoldMatDir + "/GoldMap01_Signs.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(signShader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            mat.shader = signShader;
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", atlas);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", atlas);
            mat.mainTexture = atlas;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            mat.color = Color.white;
            EditorUtility.SetDirty(mat);

            for (int i = 0; i < bp.Signs.Count && i < cols * rows; i++)
            {
                GoldMap01Blueprint.SignDef s = bp.Signs[i];
                int col = i % cols;
                int row = i / cols;
                float u0 = (col * cellW + 0.5f) / atlasW;
                float u1 = ((col + 1) * cellW - 0.5f) / atlasW;
                float v0 = (row * cellH + 0.5f) / atlasH;
                float v1 = ((row + 1) * cellH - 0.5f) / atlasH;

                Transform signsParent = GetFloorChildFolder(floorRoots, s.FloorIndex, "Signage");
                var go = new GameObject("Sign_" + i + "_" + s.Title);
                go.transform.SetParent(signsParent, false);
                go.transform.position = s.Position;
                Vector2 n = s.Normal.sqrMagnitude > 0.001f ? s.Normal.normalized : Vector2.down;
                go.transform.rotation = Quaternion.LookRotation(new Vector3(-n.x, 0f, -n.y), Vector3.up);
                go.transform.localScale = new Vector3(s.Size.x, s.Size.y, 1f);

                MeshFilter mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = BuildTexturedQuadMesh("SignQuad_" + i, u0, v0, u1, v1);

                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        static Mesh BuildTexturedQuadMesh(string name, float u0, float v0, float u1, float v1)
        {
            var mesh = new Mesh { name = name };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f)
            };
            mesh.normals = new[]
            {
                Vector3.back,
                Vector3.back,
                Vector3.back,
                Vector3.back
            };
            mesh.uv = new[]
            {
                new Vector2(u0, v0),
                new Vector2(u1, v0),
                new Vector2(u0, v1),
                new Vector2(u1, v1)
            };
            mesh.triangles = new[] { 0, 2, 3, 0, 3, 1 };
            mesh.RecalculateBounds();
            return mesh;
        }

        static void RenderSignCell(
            Color32[] pixels,
            int atlasW,
            int cellX,
            int cellY,
            int cellW,
            int cellH,
            string title,
            string subtitle,
            Color bgColor,
            Color fgColor)
        {
            Color32 bg = bgColor;
            Color32 fg = fgColor;
            Color32 border = Color.Lerp(bgColor, fgColor, 0.35f);
            Color32 subColor = Color.Lerp(fgColor, bgColor, 0.16f);

            for (int y = 0; y < cellH; y++)
            {
                bool isBorder = y < 4 || y >= cellH - 4;
                int rowOff = (cellY + y) * atlasW + cellX;
                for (int x = 0; x < cellW; x++)
                {
                    pixels[rowOff + x] = (isBorder || x < 4 || x >= cellW - 4) ? border : bg;
                }
            }

            if (string.IsNullOrEmpty(subtitle))
            {
                DrawBitmapLineCentered(pixels, atlasW, cellX, cellY, cellW, cellH, title, cellH / 2, cellW - 24, cellH - 28, fg);
            }
            else
            {
                DrawBitmapLineCentered(pixels, atlasW, cellX, cellY, cellW, cellH, title, (int)(cellH * 0.66f), cellW - 20, (int)(cellH * 0.42f), fg);
                DrawBitmapLineCentered(pixels, atlasW, cellX, cellY, cellW, cellH, subtitle, (int)(cellH * 0.28f), cellW - 24, (int)(cellH * 0.26f), subColor);
            }
        }

        static void DrawBitmapLineCentered(
            Color32[] pixels,
            int atlasW,
            int cellX,
            int cellY,
            int cellW,
            int cellH,
            string text,
            int centerLocalY,
            int maxW,
            int maxH,
            Color32 color)
        {
            if (string.IsNullOrEmpty(text)) return;
            int totalCols = text.Length * 6 - 1;
            int scaleX = Mathf.Max(1, maxW / totalCols);
            int scaleY = Mathf.Max(1, maxH / 7);
            scaleY = Mathf.Min(scaleY, scaleX + 2);
            int drawW = totalCols * scaleX;
            int drawH = 7 * scaleY;
            int startX = (cellW - drawW) / 2;
            int startY = centerLocalY - drawH / 2;

            for (int c = 0; c < text.Length; c++)
            {
                byte[] rows = GetGlyph5x7(text[c]);
                int gx = startX + c * 6 * scaleX;
                for (int r = 0; r < 7; r++)
                {
                    byte bits = rows[r];
                    int py0 = startY + (6 - r) * scaleY;
                    for (int col = 0; col < 5; col++)
                    {
                        if ((bits & (1 << (4 - col))) == 0) continue;
                        int px0 = gx + col * scaleX;
                        for (int sy = 0; sy < scaleY; sy++)
                        {
                            int ly = py0 + sy;
                            if (ly < 0 || ly >= cellH) continue;
                            int rowOff = (cellY + ly) * atlasW + cellX;
                            for (int sx = 0; sx < scaleX; sx++)
                            {
                                int lx = px0 + sx;
                                if (lx >= 0 && lx < cellW) pixels[rowOff + lx] = color;
                            }
                        }
                    }
                }
            }
        }

        static byte[] GetGlyph5x7(char c)
        {
            // Keep lowercase 'v' as a crisp down-arrow while treating other letters as uppercase.
            if (c == 'v') return new byte[] { 0x04, 0x04, 0x04, 0x04, 0x15, 0x0E, 0x04 };
            if (c == '^') return new byte[] { 0x04, 0x0E, 0x15, 0x04, 0x04, 0x04, 0x04 };

            switch (char.ToUpperInvariant(c))
            {
                case 'A': return new byte[] { 0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 };
                case 'B': return new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E };
                case 'C': return new byte[] { 0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E };
                case 'D': return new byte[] { 0x1E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x1E };
                case 'E': return new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F };
                case 'F': return new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10 };
                case 'G': return new byte[] { 0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F };
                case 'H': return new byte[] { 0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 };
                case 'I': return new byte[] { 0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E };
                case 'J': return new byte[] { 0x07, 0x02, 0x02, 0x02, 0x12, 0x12, 0x0C };
                case 'K': return new byte[] { 0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11 };
                case 'L': return new byte[] { 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F };
                case 'M': return new byte[] { 0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11 };
                case 'N': return new byte[] { 0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11 };
                case 'O': return new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E };
                case 'P': return new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10 };
                case 'Q': return new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D };
                case 'R': return new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11 };
                case 'S': return new byte[] { 0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E };
                case 'T': return new byte[] { 0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04 };
                case 'U': return new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E };
                case 'V': return new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04 };
                case 'W': return new byte[] { 0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11 };
                case 'X': return new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11 };
                case 'Y': return new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04 };
                case 'Z': return new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F };
                case '0': return new byte[] { 0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E };
                case '1': return new byte[] { 0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E };
                case '2': return new byte[] { 0x0E, 0x11, 0x01, 0x06, 0x08, 0x10, 0x1F };
                case '3': return new byte[] { 0x1E, 0x01, 0x01, 0x0E, 0x01, 0x01, 0x1E };
                case '4': return new byte[] { 0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02 };
                case '5': return new byte[] { 0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E };
                case '6': return new byte[] { 0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E };
                case '7': return new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08 };
                case '8': return new byte[] { 0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E };
                case '9': return new byte[] { 0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C };
                case '#': return new byte[] { 0x0A, 0x0A, 0x1F, 0x0A, 0x1F, 0x0A, 0x0A };
                case '&': return new byte[] { 0x0C, 0x12, 0x14, 0x08, 0x15, 0x12, 0x0D };
                case '_': return new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x1F };
                case '-': return new byte[] { 0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00 };
                case '.': return new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C };
                case '/': return new byte[] { 0x01, 0x02, 0x02, 0x04, 0x08, 0x08, 0x10 };
                case ':': return new byte[] { 0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00 };
                case '!': return new byte[] { 0x04, 0x04, 0x04, 0x04, 0x04, 0x00, 0x04 };
                default:  return new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
            }
        }

        static void BuildLights(GoldMap01Blueprint bp, Transform[] floorRoots)
        {
            for (int i = 0; i < bp.Lights.Count; i++)
            {
                GoldMap01Blueprint.LightDef ld = bp.Lights[i];
                Transform lightsParent = GetFloorChildFolder(floorRoots, ld.FloorIndex, "Lighting");
                var go = new GameObject(string.Format("PointLight_F{0}_{1}", ld.FloorIndex + 1, i));
                go.transform.SetParent(lightsParent, false);
                go.transform.position = ld.Position;
                Light l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.color = ld.Color;
                l.range = ld.Range;
                l.intensity = ld.Intensity;
                l.shadows = LightShadows.None;
            }
        }

        static List<Rect> SubdivideExcluding(Rect area, List<Rect> cutouts)
        {
            if (cutouts == null || cutouts.Count == 0) return new List<Rect> { area };
            var xs = new List<float> { area.xMin, area.xMax };
            var zs = new List<float> { area.yMin, area.yMax };
            for (int i = 0; i < cutouts.Count; i++)
            {
                Rect c = cutouts[i];
                if (!area.Overlaps(c)) continue;
                xs.Add(Mathf.Clamp(c.xMin, area.xMin, area.xMax));
                xs.Add(Mathf.Clamp(c.xMax, area.xMin, area.xMax));
                zs.Add(Mathf.Clamp(c.yMin, area.yMin, area.yMax));
                zs.Add(Mathf.Clamp(c.yMax, area.yMin, area.yMax));
            }
            xs.Sort();
            zs.Sort();
            Deduplicate(xs);
            Deduplicate(zs);

            var result = new List<Rect>();
            for (int x = 0; x + 1 < xs.Count; x++)
            {
                for (int z = 0; z + 1 < zs.Count; z++)
                {
                    float w = xs[x + 1] - xs[x];
                    float h = zs[z + 1] - zs[z];
                    if (w < 0.01f || h < 0.01f) continue;
                    var cell = new Rect(xs[x], zs[z], w, h);
                    bool insideCutout = false;
                    for (int c = 0; c < cutouts.Count; c++)
                    {
                        if (cutouts[c].Contains(cell.center)) { insideCutout = true; break; }
                    }
                    if (!insideCutout) result.Add(cell);
                }
            }
            return result;
        }

        static void Deduplicate(List<float> values)
        {
            for (int i = values.Count - 1; i > 0; i--)
            {
                if (Mathf.Abs(values[i] - values[i - 1]) < 0.002f) values.RemoveAt(i);
            }
        }

        static Dictionary<string, Material> BuildMaterialLookup()
        {
            Directory.CreateDirectory(GoldMatDir);
            var map = new Dictionary<string, Material>();

            string[] artSets =
            {
                "ConcreteWall", "ConcreteFloor", "DiamondPlate", "IndustrialPaint", "HazardPaint",
                "CarpetTile", "EpoxyFloor", "WoodPanel", "PaintedWall", "ServerPanel",
                "VinylFloor", "TileFloor", "CleanPanel", "ColdMetal", "CeramicWall",
                "VenueCarpet", "WoodFloor", "PlasterWall", "RubberFloor", "RubberStair",
                "MetalGrate", "Ceiling", "Column", "Core", "Stair", "Wall", "Floor"
            };
            for (int i = 0; i < artSets.Length; i++)
            {
                Material m = AssetDatabase.LoadAssetAtPath<Material>(ArtMatDir + "/" + artSets[i] + ".mat");
                if (m != null) map[artSets[i]] = m;
            }

            map["GlassPartition"] = CreateOrUpdateGlassMaterial(GoldMatDir + "/GlassPartition.mat");
            map["AtriumRailing"] = CreateOrUpdateLitColor(GoldMatDir + "/AtriumRailing.mat", new Color(0.18f, 0.20f, 0.24f), 0.45f, Color.black);
            map["LightPanelWarm"] = CreateOrUpdateLitColor(GoldMatDir + "/LightPanelWarm.mat", new Color(1f, 0.96f, 0.86f), 0.2f, new Color(4.5f, 4.1f, 3.3f));
            map["LightPanelCool"] = CreateOrUpdateLitColor(GoldMatDir + "/LightPanelCool.mat", new Color(0.88f, 0.95f, 1f), 0.2f, new Color(3.6f, 4.3f, 5.0f));
            map["LightPanelClinical"] = CreateOrUpdateLitColor(GoldMatDir + "/LightPanelClinical.mat", new Color(0.82f, 0.98f, 1f), 0.2f, new Color(3.4f, 4.8f, 5.0f));
            map["BeaconExtraction"] = CreateOrUpdateLitColor(GoldMatDir + "/BeaconExtraction.mat", new Color(0.95f, 0.68f, 0.22f), 0.2f, new Color(1.4f, 0.72f, 0.16f));
            map["BeaconGate"] = CreateOrUpdateLitColor(GoldMatDir + "/BeaconGate.mat", new Color(0.22f, 0.72f, 0.96f), 0.3f, new Color(0.25f, 1.0f, 1.4f));
            map["BeaconSpawn"] = CreateOrUpdateLitColor(GoldMatDir + "/BeaconSpawn.mat", new Color(0.22f, 0.58f, 0.35f), 0.2f, new Color(0.10f, 0.32f, 0.16f));

            return map;
        }

        static Material CreateOrUpdateGlassMaterial(string path)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader);
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = shader;
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_AlphaClip", 0f);
            m.SetFloat("_Smoothness", 0.85f);
            m.SetFloat("_Metallic", 0.05f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHATEST_ON");
            m.renderQueue = (int)RenderQueue.Transparent;
            var glassColor = new Color(0.70f, 0.86f, 0.94f, 0.26f);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", glassColor);
            if (m.HasProperty("_Color")) m.SetColor("_Color", glassColor);
            EditorUtility.SetDirty(m);
            return m;
        }

        static Material CreateOrUpdateLitColor(string path, Color baseColor, float smoothness, Color emission)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader);
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = shader;
            m.SetFloat("_Surface", 0f);
            m.SetFloat("_ZWrite", 1f);
            m.SetFloat("_Smoothness", smoothness);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", baseColor);
            if (m.HasProperty("_Color")) m.SetColor("_Color", baseColor);
            if (emission.maxColorComponent > 0.001f)
            {
                m.EnableKeyword("_EMISSION");
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            else
            {
                m.DisableKeyword("_EMISSION");
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        static Material ResolveMaterial(Dictionary<string, Material> map, string key)
        {
            if (map.TryGetValue(key, out Material m) && m != null) return m;
            if (map.TryGetValue("Wall", out Material wall) && wall != null) return wall;
            return null;
        }

        sealed class MeshBucket
        {
            public int FloorIndex;
            public string Tag;
            public string MaterialKey;
            public bool HasCollider;
            public bool CastShadows;
            public readonly FloorGeometry.MeshAccum Accum = new FloorGeometry.MeshAccum();
        }

        static MeshBucket GetBucket(
            Dictionary<string, MeshBucket> buckets,
            int floorIndex,
            string tag,
            string materialKey,
            bool hasCollider,
            bool castShadows)
        {
            string k = floorIndex + "|" + tag + "|" + materialKey + "|" + hasCollider + "|" + castShadows;
            if (!buckets.TryGetValue(k, out MeshBucket b))
            {
                b = new MeshBucket
                {
                    FloorIndex = floorIndex,
                    Tag = tag,
                    MaterialKey = materialKey,
                    HasCollider = hasCollider,
                    CastShadows = castShadows
                };
                buckets[k] = b;
            }
            return b;
        }

        static void RegisterSceneInBuildSettings(string scenePath)
        {
            var scenes = new List<EditorBuildSettingsScene> { new EditorBuildSettingsScene(scenePath, true) };
            EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes;
            for (int i = 0; i < existing.Length; i++)
            {
                if (existing[i] != null && existing[i].path != scenePath) scenes.Add(existing[i]);
            }
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
