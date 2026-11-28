using System;
using System.Collections.Generic;
using EscapeFromWork.Gameplay;
using EscapeFromWork.Rules;
using UnityEngine;

namespace EscapeFromWork.UI
{
    /// <summary>对局 HUD：时钟/阶段、生命护甲、撤离读条、事件流水、提示与结局覆盖。</summary>
    public sealed class RaidHud : MonoBehaviour
    {
        public RaidSession Session;
        public float EventLifetime = 8f;
        public int MaxEvents = 4;

        struct Line
        {
            public float At;
            public string Text;
        }

        readonly List<Line> _lines = new List<Line>(8);
        Texture2D _white;
        GUIStyle _label;
        bool _hidden;

        void Start()
        {
            _hidden = Application.isBatchMode || HasCommandLineArg("-towerCapture");
            if (Session == null) Session = FindObjectOfType<RaidSession>();
            if (Session != null) Session.RaidEventRaised += OnRaidEvent;
        }

        void OnDestroy()
        {
            if (Session != null) Session.RaidEventRaised -= OnRaidEvent;
            if (_white != null) Destroy(_white);
        }

        void OnRaidEvent(RaidEvent ev)
        {
            _lines.Add(new Line { At = Time.time, Text = ev.Message });
            while (_lines.Count > 16) _lines.RemoveAt(0);
        }

        void OnGUI()
        {
            if (_hidden) return;
            if (Session == null) Session = FindObjectOfType<RaidSession>();
            if (Session == null || Session.Run == null) return;

            EnsureStyles();
            RunState run = Session.Run;
            float w = Screen.width;
            float h = Screen.height;

            DrawClock(run, w);
            DrawVitals(run, h);
            DrawChannel(run, w, h);
            DrawEvents(w, h);
            DrawHint(w);
            if (run.IsOver) DrawOutcome(run, w, h);
        }

        void EnsureStyles()
        {
            if (_white == null)
            {
                _white = new Texture2D(1, 1);
                _white.SetPixel(0, 0, Color.white);
                _white.Apply();
            }
            if (_label == null)
            {
                _label = new GUIStyle(GUI.skin.label);
                _label.fontSize = 14;
            }
        }

        void DrawClock(RunState run, float w)
        {
            float remaining = run.TimeRemaining;
            int minutes = Mathf.FloorToInt(remaining / 60f);
            int seconds = Mathf.FloorToInt(remaining % 60f);
            string text = string.Format("{0:00}:{1:00}  {2}", minutes, seconds, PhaseName(run.Phase));
            Color previous = GUI.color;
            if (run.Phase == RaidPhase.Closing) GUI.color = new Color(1f, 0.45f, 0.4f);
            GUI.Label(new Rect(w - 220f, 10f, 210f, 22f), text, _label);
            GUI.color = previous;
        }

        void DrawVitals(RunState run, float h)
        {
            TeamMember local = run.Local;
            if (local == null || local.Vitals == null) return;
            VitalsModel vitals = local.Vitals;

            var rect = new Rect(16f, h - 96f, 240f, 14f);
            GUI.Label(new Rect(rect.x, rect.y - 20f, 240f, 18f), "生命", _label);
            DrawBar(rect, Mathf.Clamp01(vitals.Health / DamageTuning.MaxHealth), new Color(0.86f, 0.31f, 0.29f));

            ArmorState armor = vitals.Armor;
            var armorRect = new Rect(16f, h - 52f, 240f, 10f);
            string armorText = armor == null || armor.Tier == ArmorTier.Unarmored
                ? "护甲：无"
                : string.Format("护甲：{0}  {1:0} / {2:0}", armor.Tier, armor.Durability, armor.MaxDurability);
            GUI.Label(new Rect(16f, h - 72f, 260f, 18f), armorText, _label);
            if (armor != null && armor.MaxDurability > 0f)
            {
                DrawBar(armorRect, Mathf.Clamp01(armor.Durability / armor.MaxDurability), new Color(0.45f, 0.63f, 0.86f));
            }

            string status = "状态：正常";
            if (vitals.State == VitalState.Downed)
            {
                status = string.Format("倒地 · 流血 {0:0}s", vitals.BleedRemaining);
                if (vitals.SelfRescueCharges > 0) status += " · H 自救";
            }
            else if (vitals.State == VitalState.Dead)
            {
                status = "阵亡";
            }
            if (run.ReviveInProgress) status += string.Format(" · 救援中 {0:0.0} / {1:0.0}s", run.ReviveProgress, run.Config.ReviveSeconds);
            GUI.Label(new Rect(16f, h - 32f, 360f, 18f), status, _label);
        }

        void DrawChannel(RunState run, float w, float h)
        {
            TeamMember local = run.Local;
            if (local == null || string.IsNullOrEmpty(local.ChannelId)) return;
            float duration = run.ChannelDuration(local.ChannelId);
            if (duration <= 0f) return;
            float progress = run.ChannelProgress("local");
            var rect = new Rect(w * 0.5f - 120f, h - 130f, 240f, 12f);
            DrawBar(rect, Mathf.Clamp01(progress / duration), new Color(0.35f, 0.8f, 0.45f));
            GUI.Label(new Rect(rect.x, rect.y - 20f, 240f, 18f), string.Format("撤离中 {0:0.0} / {1:0.0} s", progress, duration), _label);
        }

        void DrawEvents(float w, float h)
        {
            float now = Time.time;
            int shown = 0;
            for (int i = _lines.Count - 1; i >= 0 && shown < MaxEvents; i--)
            {
                float age = now - _lines[i].At;
                if (age > EventLifetime) continue;
                Color previous = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(1f - age / EventLifetime));
                GUI.Label(new Rect(w - 320f, h - 40f - shown * 20f, 300f, 18f), _lines[i].Text, _label);
                GUI.color = previous;
                shown++;
            }
        }

        void DrawHint(float w)
        {
            if (string.IsNullOrEmpty(Session.Hint)) return;
            GUI.Label(new Rect(w * 0.5f - 200f, 40f, 400f, 20f), Session.Hint, _label);
        }

        void DrawOutcome(RunState run, float w, float h)
        {
            var rect = new Rect(w * 0.5f - 160f, h * 0.5f - 50f, 320f, 100f);
            GUI.Box(rect, GUIContent.none);
            string text;
            switch (run.Outcome)
            {
                case RaidOutcome.Extracted: text = "撤离成功"; break;
                case RaidOutcome.Dead: text = "阵亡"; break;
                case RaidOutcome.Timeout: text = "未撤离（超时）"; break;
                default: text = "对局结束"; break;
            }
            GUI.Label(new Rect(rect.x, rect.y + 20f, rect.width, 24f), text, _label);
            GUI.Label(new Rect(rect.x, rect.y + 52f, rect.width, 20f), "R 重开一局", _label);
        }

        void DrawBar(Rect rect, float fill, Color color)
        {
            Color previous = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(rect, _white);
            GUI.color = color;
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width * Mathf.Clamp01(fill), rect.height), _white);
            GUI.color = previous;
        }

        static string PhaseName(RaidPhase phase)
        {
            switch (phase)
            {
                case RaidPhase.Infiltration: return "进楼";
                case RaidPhase.Sweep: return "搜刮";
                case RaidPhase.Decision: return "选择撤离";
                case RaidPhase.Extraction: return "撤离窗口";
                case RaidPhase.Closing: return "即将关闭";
                default: return phase.ToString();
            }
        }

        static bool HasCommandLineArg(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
