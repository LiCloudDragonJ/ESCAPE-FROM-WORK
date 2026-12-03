using System.Collections.Generic;
using System.IO;
using EscapeFromWork.Gameplay;
using UnityEditor;
using UnityEngine;

namespace EscapeFromWork.EditorTools
{
    /// <summary>
    /// GoldMap01 全套验收出图：4 层去顶鸟瞰、4 层拉开展开图、4 张平面图、7 张第一人称英雄视角。
    /// 菜单：Escape From Work / GoldMap / Capture GoldMap01 Screenshots。
    /// </summary>
    public static class GoldMap01Capture
    {
        const string OutDir = "docs/3d-rebuild/screenshots";
        const int Width = 1920;
        const int Height = 1080;

        [MenuItem("Escape From Work/GoldMap/Capture GoldMap01 Screenshots")]
        public static void CaptureAll()
        {
            GoldMap01Builder.Build();
            string outFull = Path.GetFullPath(Path.Combine(Application.dataPath, "../../" + OutDir));
            Directory.CreateDirectory(outFull);

            GameObject arch = GameObject.Find("GoldMap01_Architecture");
            if (arch == null)
            {
                Debug.LogError("[GoldMap] GoldMap01_Architecture not found after Build.");
                return;
            }

            // 临时日光帮助俯视与展开图看清空间体块
            var sunGo = new GameObject("CaptureSun");
            Light sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 0.75f;
            sun.color = new Color(1f, 0.97f, 0.92f);
            sunGo.transform.rotation = Quaternion.Euler(54f, -32f, 0f);

            var camGo = new GameObject("GoldCaptureCamera");
            Camera cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 320f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.06f, 0.07f, 1f);

            var floorGos = new GameObject[4];
            var floorCeilings = new List<GameObject>[4];
            for (int f = 0; f < 4; f++)
            {
                Transform t = arch.transform.Find("Floor_" + (25 + f) + "F");
                floorGos[f] = t != null ? t.gameObject : null;
                floorCeilings[f] = new List<GameObject>();
                if (t == null) continue;
                for (int c = 0; c < t.childCount; c++)
                {
                    GameObject child = t.GetChild(c).gameObject;
                    if (child.name.StartsWith("Ceiling_") || child.name.StartsWith("LightPanel_") || child.name.StartsWith("Roof_"))
                    {
                        floorCeilings[f].Add(child);
                    }
                }
            }

            // 1. 7 张第一人称英雄实景（全部楼层完整开启、吊顶开启）
            sun.intensity = 0.15f;
            cam.fieldOfView = 76f;
            cam.orthographic = false;

            float y1 = 1.62f;
            float y2 = GoldMap01Blueprint.FloorToFloor + 1.62f;
            float y3 = 2f * GoldMap01Blueprint.FloorToFloor + 1.62f;
            float y4 = 3f * GoldMap01Blueprint.FloorToFloor + 1.62f;

            Shot(cam, new Vector3(25.4f, y1, 19.6f), new Vector3(43.0f, y1 - 0.25f, 34.0f), Path.Combine(outFull, "gold01-fp-f1-loading.png"));
            Shot(cam, new Vector3(26.5f, y2, 20.0f), new Vector3(40.5f, y3 + 1.4f, 31.5f), Path.Combine(outFull, "gold01-fp-f2-atrium.png"));
            Shot(cam, new Vector3(56.0f, y2, 19.2f), new Vector3(61.5f, y2 - 0.1f, 23.5f), Path.Combine(outFull, "gold01-fp-f2-server.png"));
            Shot(cam, new Vector3(26.5f, y3, 20.5f), new Vector3(38.0f, y2 - 0.8f, 30.0f), Path.Combine(outFull, "gold01-fp-f3-mezzanine.png"));
            Shot(cam, new Vector3(9.5f, y3, 12.0f), new Vector3(18.5f, y3 - 0.2f, 4.2f), Path.Combine(outFull, "gold01-fp-f3-medical.png"));
            Shot(cam, new Vector3(26.5f, y4, 21.5f), new Vector3(41.0f, y4 - 0.1f, 33.5f), Path.Combine(outFull, "gold01-fp-f4-executive.png"));
            Shot(cam, new Vector3(19.0f, y1, 18.8f), new Vector3(19.4f, y1 + 1.1f, 25.0f), Path.Combine(outFull, "gold01-fp-stair.png"));

            // 2. 四层去顶鸟瞰与正交俯视平面图
            sun.intensity = 0.85f;
            for (int f = 0; f < 4; f++)
            {
                for (int j = 0; j < 4; j++)
                {
                    if (floorGos[j] != null) floorGos[j].SetActive(j == f);
                }
                SetActiveList(floorCeilings[f], false);

                float fy = f * GoldMap01Blueprint.FloorToFloor;
                cam.orthographic = false;
                cam.fieldOfView = 48f;
                Shot(cam, new Vector3(-16f, fy + 38f, -14f), new Vector3(36f, fy, 28f),
                    Path.Combine(outFull, "gold01-f" + (f + 1) + ".png"));

                cam.orthographic = true;
                cam.orthographicSize = 31f;
                ShotTopDown(cam, new Vector3(36f, fy + 30f, 28f),
                    Path.Combine(outFull, "gold01-plan-f" + (f + 1) + ".png"));

                SetActiveList(floorCeilings[f], true);
            }

            // 3. 四层垂直展开堆叠图
            for (int f = 0; f < 4; f++)
            {
                if (floorGos[f] != null)
                {
                    floorGos[f].SetActive(true);
                    floorGos[f].transform.localPosition = new Vector3(f * 2f, f * 6.0f, f * 2f);
                }
                SetActiveList(floorCeilings[f], false);
            }
            cam.orthographic = false;
            cam.fieldOfView = 44f;
            Shot(cam, new Vector3(-34f, 52f, -34f), new Vector3(38f, 18f, 30f), Path.Combine(outFull, "gold01-stack.png"));

            // 恢复状态并清理临时灯光与相机
            for (int f = 0; f < 4; f++)
            {
                if (floorGos[f] != null) floorGos[f].transform.localPosition = Vector3.zero;
                SetActiveList(floorCeilings[f], true);
            }
            Object.DestroyImmediate(sunGo);
            Object.DestroyImmediate(camGo);
            Debug.Log("[GoldMap] All GoldMap01 screenshots written -> " + outFull);
        }

        static void SetActiveList(List<GameObject> list, bool active)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null) list[i].SetActive(active);
            }
        }

        static void Shot(Camera camera, Vector3 eye, Vector3 target, string path)
        {
            camera.transform.position = eye;
            camera.transform.LookAt(target);
            RenderToPng(camera, Width, Height, path);
        }

        static void ShotTopDown(Camera camera, Vector3 eye, string path)
        {
            camera.transform.position = eye;
            camera.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            RenderToPng(camera, Width, Height, path);
        }

        static void RenderToPng(Camera camera, int w, int h, string path)
        {
            camera.aspect = w / (float)h;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            camera.targetTexture = null;
            RenderTexture.active = null;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(tex);
            Debug.Log("[GoldMap] shot " + path);
        }
    }
}
