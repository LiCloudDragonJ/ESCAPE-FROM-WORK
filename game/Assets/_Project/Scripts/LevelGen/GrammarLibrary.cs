using System;
using UnityEngine;

namespace EscapeFromWork.LevelGen
{
    /// <summary>
    /// 区域语法：一片区域内部"怎么切房间、走廊多宽、朝向偏多少"的参数表。
    /// 纯数据，WP3a 阶段还没有任何生成代码消费它（WP3b 才会按它铺区域）。
    /// </summary>
    public struct FloorGrammar
    {
        /// <summary>语法 id（"grid" / "cubicle" / "tilt+14" …），主题签名表按它引用。</summary>
        public string Id;
        /// <summary>房间最小面积（㎡）。</summary>
        public float MinRoomArea;
        /// <summary>房间最大面积（㎡）。</summary>
        public float MaxRoomArea;
        /// <summary>走廊间距（m）；0 = 区内不出走廊（整块大房间，见 span/hall）。</summary>
        public float CorridorSpacing;
        /// <summary>走廊宽度（m），3.6 或 2.7；Spacing=0 时无意义，但仍填参考值 2.7。</summary>
        public float CorridorWidth;
        /// <summary>
        /// 朝向抖动（弧度）。对称语法存正的数量级（表示 ±YawJitter）；
        /// tilt 开头的是固定偏角，保留正负号（tilt+14 → +14°，tilt-9 → −9°）。
        /// </summary>
        public float YawJitter;
    }

    /// <summary>8 套区域语法的参数表，顺序固定（测试按下标断言）。</summary>
    public static class GrammarLibrary
    {
        public static readonly FloorGrammar[] All =
        {
            G("grid",     40f,  90f, 16f, 2.7f,  3f),
            G("cubicle",  25f,  60f, 12f, 2.7f,  3f),
            G("gallery",  18f,  70f, 10f, 2.7f,  2f),
            G("strip",   120f, 400f, 24f, 3.6f,  4f),
            G("span",    200f, 900f,  0f, 2.7f,  5f),
            G("hall",    150f, 500f,  0f, 2.7f,  5f),
            G("tilt+14",  40f, 130f, 16f, 2.7f, 14f),
            G("tilt-9",   45f, 140f, 16f, 2.7f, -9f),
        };

        static FloorGrammar G(string id, float min, float max, float spacing, float width, float yawDegrees)
        {
            FloorGrammar g;
            g.Id = id;
            g.MinRoomArea = min;
            g.MaxRoomArea = max;
            g.CorridorSpacing = spacing;
            g.CorridorWidth = width;
            g.YawJitter = yawDegrees * Mathf.Deg2Rad;
            return g;
        }

        /// <summary>按 id 取语法；找不到直接抛，不静默兜底（兜底会把参数表里的错拼掩盖成"某套语法"）。</summary>
        public static FloorGrammar Get(string id)
        {
            int i = IndexOf(id);
            if (i < 0) throw new ArgumentException("未知区域语法: " + (id ?? "null"), "id");
            return All[i];
        }

        public static bool Has(string id)
        {
            return IndexOf(id) >= 0;
        }

        static int IndexOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return -1;
            for (int i = 0; i < All.Length; i++) if (All[i].Id == id) return i;
            return -1;
        }
    }
}
