// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// The planner's look: cards with a title and a short explanation (hidden with the planner's "?" button), coloured pills for
// lane types, chips for counts, a tab bar, primary and danger buttons, built-in icons with a text fallback. IMGUI only, so
// it draws the same in Unity 2022.3 and Unity 6.

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    static class VDGui
    {
        const string HelpKey = "OTTLabs.VertexDrive.Planner.Help";
        const string FoldKey = "OTTLabs.VertexDrive.Planner.Fold.";

        /// <summary>Show the explanations under card titles and tabs.</summary>
        public static bool Help { get => EditorPrefs.GetBool(HelpKey, true); set => EditorPrefs.SetBool(HelpKey, value); }

        static bool Pro => EditorGUIUtility.isProSkin;
        public static Color Accent => Pro ? new Color(0.32f, 0.62f, 0.98f) : new Color(0.15f, 0.43f, 0.85f);
        public static Color Ok => Pro ? new Color(0.36f, 0.78f, 0.45f) : new Color(0.15f, 0.55f, 0.25f);
        public static Color Warn => Pro ? new Color(0.98f, 0.75f, 0.28f) : new Color(0.75f, 0.5f, 0.05f);
        public static Color Danger => Pro ? new Color(0.95f, 0.38f, 0.35f) : new Color(0.75f, 0.18f, 0.15f);
        public static Color Muted => Pro ? new Color(0.62f, 0.64f, 0.67f) : new Color(0.36f, 0.37f, 0.4f);
        static Color CardBg => Pro ? new Color(0.235f, 0.235f, 0.24f) : new Color(0.86f, 0.86f, 0.87f);
        static Color CardLine => Pro ? new Color(0.14f, 0.14f, 0.15f) : new Color(0.66f, 0.66f, 0.68f);
        public static Color RowAlt => Pro ? new Color(1f, 1f, 1f, 0.035f) : new Color(0f, 0f, 0f, 0.045f);
        public static Color RowSel => new Color(Accent.r, Accent.g, Accent.b, 0.32f);
        public static Color RowPrimary => new Color(Accent.r, Accent.g, Accent.b, 0.5f);

        static GUIStyle card, title, muted, mutedWrap, sub, chip, pill, tab, big, value;
        public static GUIStyle MutedLabel { get { Init(); return muted; } }
        public static GUIStyle MutedWrap { get { Init(); return mutedWrap; } }
        public static GUIStyle Value { get { Init(); return value; } }
        public static GUIStyle Big { get { Init(); return big; } }

        static void Init()
        {
            if (card != null) return;
            card = new GUIStyle { padding = new RectOffset(9, 9, 7, 8), margin = new RectOffset(4, 4, 3, 5) };
            title = new GUIStyle(EditorStyles.boldLabel) { fontSize = 12, alignment = TextAnchor.MiddleLeft };
            muted = new GUIStyle(EditorStyles.miniLabel) { richText = true };
            muted.normal.textColor = Muted;
            mutedWrap = new GUIStyle(muted) { wordWrap = true, fontSize = 10 };
            sub = new GUIStyle(EditorStyles.miniBoldLabel) { margin = new RectOffset(0, 0, 6, 1) };
            sub.normal.textColor = Muted;
            chip = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(7, 7, 1, 1) };
            pill = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(4, 4, 0, 0) };
            tab = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, fontSize = 11, imagePosition = ImagePosition.ImageLeft };
            big = new GUIStyle(GUI.skin.button) { fontSize = 11, fixedHeight = 26f, fontStyle = FontStyle.Bold };
            value = new GUIStyle(EditorStyles.label) { richText = true, wordWrap = true };
        }

        static readonly Dictionary<string, Texture> Icons = new Dictionary<string, Texture>();

        /// <summary>A built-in editor icon by name (the dark skin's "d_" variant first), null when this Unity has none.</summary>
        public static Texture IconTexture(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (Icons.TryGetValue(name, out var t)) return t;
            t = (Pro ? EditorGUIUtility.FindTexture("d_" + name) : null) ?? EditorGUIUtility.FindTexture(name);
            if (t == null && name.EndsWith(" Icon"))
            {
                // a component's icon ("Light Icon"): the type's own icon, as the Inspector shows it
                string type = "UnityEngine." + name.Substring(0, name.Length - 5);
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var ty = asm.GetType(type, false);
                    if (ty == null) continue;
                    t = EditorGUIUtility.ObjectContent(null, ty).image;
                    break;
                }
            }
            Icons[name] = t;
            return t;
        }

        public static GUIContent Icon(string name, string text, string tip = null)
        {
            var t = IconTexture(name);
            return t != null ? new GUIContent(string.IsNullOrEmpty(text) ? "" : " " + text, t, tip) : new GUIContent(text, tip);
        }

        static void Round(Rect r, Color c, float radius, float border = 0f)
        {
            if (Event.current.type == EventType.Repaint)
                GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, c, border, radius);
        }

        // ------------------------------------------------------------------ cards

        /// <summary>A card: a rounded box with a title row (icon, title, whatever `right` draws at the right end) and an
        /// explanation under it. With a fold key the title row folds the card; Open says whether to draw its content.</summary>
        public sealed class Card : IDisposable
        {
            public readonly bool Open = true;

            public Card(string titleText, string help = null, string icon = null, Action right = null, string fold = null, bool foldDefault = true)
            {
                Init();
                var r = EditorGUILayout.BeginVertical(card);
                Round(r, CardBg, 6f);
                Round(r, CardLine, 6f, 1f);
                if (titleText == null) return;
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (fold != null)
                    {
                        Open = EditorPrefs.GetBool(FoldKey + fold, foldDefault);
                        var ar = GUILayoutUtility.GetRect(13f, 18f, GUILayout.Width(13f), GUILayout.Height(18f));
                        bool now = GUI.Toggle(ar, Open, GUIContent.none, EditorStyles.foldout);
                        if (now != Open) { EditorPrefs.SetBool(FoldKey + fold, now); Open = now; }
                    }
                    var t = IconTexture(icon);
                    if (t != null) GUILayout.Label(t, GUILayout.Width(18f), GUILayout.Height(18f));
                    var lr = GUILayoutUtility.GetRect(new GUIContent(titleText), title, GUILayout.ExpandWidth(false));
                    GUI.Label(lr, titleText, title);
                    if (fold != null && Event.current.type == EventType.MouseDown && lr.Contains(Event.current.mousePosition))
                    {
                        Open = !Open; EditorPrefs.SetBool(FoldKey + fold, Open); Event.current.Use();
                    }
                    GUILayout.FlexibleSpace();
                    right?.Invoke();
                }
                if (Open && !string.IsNullOrEmpty(help) && Help) GUILayout.Label(help, mutedWrap);
                if (Open) GUILayout.Space(2f);
            }

            public void Dispose() => EditorGUILayout.EndVertical();
        }

        /// <summary>A small grey heading inside a card.</summary>
        public static void Sub(string text, string help = null)
        {
            Init();
            GUILayout.Label(text.ToUpperInvariant(), sub);
            if (!string.IsNullOrEmpty(help) && Help) GUILayout.Label(help, mutedWrap);
        }

        /// <summary>A muted explanation line (only with help on).</summary>
        public static void Explain(string text)
        {
            Init();
            if (Help && !string.IsNullOrEmpty(text)) GUILayout.Label(text, mutedWrap);
        }

        /// <summary>Label and a read-only value, as a field row.</summary>
        public static void Info(string label, string text, string tip = null)
        {
            Init();
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(new GUIContent(label, tip));
                GUILayout.Label(text, value);
            }
        }

        // ------------------------------------------------------------------ pills, chips, swatches

        public static void Pill(Rect r, string text, Color c)
        {
            Init();
            Round(r, new Color(c.r, c.g, c.b, Pro ? 0.85f : 0.9f), r.height * 0.5f);
            if (Event.current.type == EventType.Repaint)
            {
                float lum = 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
                pill.normal.textColor = lum > 0.55f ? new Color(0.08f, 0.08f, 0.1f) : Color.white;
                pill.Draw(r, text, false, false, false, false);
            }
        }

        public static void Pill(string text, Color c, float width)
        {
            var r = GUILayoutUtility.GetRect(width, 16f, GUILayout.Width(width), GUILayout.Height(16f));
            r.y += 1f; r.height = 14f;
            Pill(r, text, c);
        }

        /// <summary>A muted rounded chip (counts in a title row or the footer).</summary>
        public static void Chip(string text, Color? tint = null, string tip = null)
        {
            Init();
            var content = new GUIContent(text, tip);
            var size = chip.CalcSize(content);
            var r = GUILayoutUtility.GetRect(size.x, 16f, GUILayout.Width(size.x), GUILayout.Height(16f));
            r.y += 1f; r.height = 15f;
            var c = tint ?? Muted;
            Round(r, new Color(c.r, c.g, c.b, 0.22f), 7f);
            chip.normal.textColor = tint.HasValue ? c : (Pro ? new Color(0.85f, 0.86f, 0.88f) : new Color(0.15f, 0.15f, 0.18f));
            GUI.Label(r, content, chip);
        }

        public static void Swatch(Rect r, Color c) => Round(r, c, Mathf.Min(r.width, r.height) * 0.5f);

        // ------------------------------------------------------------------ buttons

        public static bool Primary(GUIContent c, params GUILayoutOption[] o) => Tinted(c, Accent, o);
        public static bool DangerButton(GUIContent c, params GUILayoutOption[] o) => Tinted(c, Danger, o);

        public static bool Tinted(GUIContent c, Color tint, params GUILayoutOption[] o)
        {
            Init();
            var bg = GUI.backgroundColor;
            GUI.backgroundColor = Color.Lerp(Color.white, tint, Pro ? 0.75f : 0.55f);
            bool r = GUILayout.Button(c, big, o);
            GUI.backgroundColor = bg;
            return r;
        }

        public static bool Button(GUIContent c, params GUILayoutOption[] o)
        {
            Init();
            return GUILayout.Button(c, big, o);
        }

        /// <summary>A segmented row (like a toolbar) that returns the chosen index.</summary>
        public static int Segments(int current, string[] items, string[] tips = null, params GUILayoutOption[] o)
        {
            var contents = new GUIContent[items.Length];
            for (int i = 0; i < items.Length; i++) contents[i] = new GUIContent(items[i], tips != null && i < tips.Length ? tips[i] : null);
            return GUILayout.Toolbar(current, contents, EditorStyles.miniButton, o);
        }

        // ------------------------------------------------------------------ tabs

        /// <summary>A tab bar across the window: icon and label per tab, the chosen one marked by an accent line.</summary>
        public static int Tabs(int current, GUIContent[] items)
        {
            Init();
            var row = GUILayoutUtility.GetRect(0f, 30f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(new Rect(row.x, row.yMax - 1f, row.width, 1f), CardLine);
            float w = row.width / items.Length;
            EditorGUIUtility.SetIconSize(new Vector2(16f, 16f));
            for (int i = 0; i < items.Length; i++)
            {
                var r = new Rect(row.x + i * w, row.y, w, row.height);
                bool on = i == current;
                if (Event.current.type == EventType.Repaint)
                {
                    if (on) EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, r.height - 1f), CardBg);
                    tab.normal.textColor = on ? (Pro ? Color.white : Color.black) : Muted;
                    tab.fontStyle = on ? FontStyle.Bold : FontStyle.Normal;
                    tab.Draw(r, items[i], false, false, on, false);
                    if (on) EditorGUI.DrawRect(new Rect(r.x + 8f, r.yMax - 3f, r.width - 16f, 3f), Accent);
                }
                if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && r.Contains(Event.current.mousePosition))
                {
                    current = i;
                    GUI.changed = true;
                    Event.current.Use();
                }
            }
            EditorGUIUtility.SetIconSize(Vector2.zero);
            return current;
        }

        // ------------------------------------------------------------------ list rows

        /// <summary>Background of a list row: striped, or the selection colour.</summary>
        public static void RowBackground(Rect r, int index, bool selected, bool primary)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (selected) EditorGUI.DrawRect(r, primary ? RowPrimary : RowSel);
            else if ((index & 1) == 1) EditorGUI.DrawRect(r, RowAlt);
        }

        /// <summary>A bar in shares, one segment per (share, colour, label): the signal cycle, a fleet's mix.</summary>
        public static void SegmentBar(float height, IList<(float share, Color colour, string label)> parts)
        {
            Init();
            var r = GUILayoutUtility.GetRect(0f, height, GUILayout.ExpandWidth(true));
            float total = 0f;
            foreach (var p in parts) total += Mathf.Max(p.share, 0f);
            if (total <= 0f) return;
            float x = r.x;
            for (int i = 0; i < parts.Count; i++)
            {
                float w = r.width * Mathf.Max(parts[i].share, 0f) / total;
                var seg = new Rect(x, r.y, w, r.height);
                if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(new Rect(seg.x, seg.y, Mathf.Max(seg.width - 1f, 0f), seg.height), parts[i].colour);
                if (!string.IsNullOrEmpty(parts[i].label) && w > 26f)
                {
                    float lum = 0.299f * parts[i].colour.r + 0.587f * parts[i].colour.g + 0.114f * parts[i].colour.b;
                    pill.normal.textColor = lum > 0.55f ? new Color(0.08f, 0.08f, 0.1f) : Color.white;
                    GUI.Label(seg, parts[i].label, pill);
                }
                x += w;
            }
        }
    }
}
