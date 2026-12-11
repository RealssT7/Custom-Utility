using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace CustomUtility.ConsoleUtility
{
    public partial class CustomConsole
    {
        private List<Suggestion> _measuredItems;
        private string _measuredHint;
        private float _measuredScale, _measuredWidth;
        private int _firstRow;

        private string Highlight(string text, IReadOnlyCollection<int> hits)
        {
            if (hits.Count == 0) return text;
            var result = new StringBuilder();
            var accent = ColorUtility.ToHtmlStringRGBA(accentColor);
            for (var i = 0; i < text.Length; i++)
            {
                var hit = hits.Contains(i);
                if (hit && (i == 0 || !hits.Contains(i - 1))) result.Append("<color=#").Append(accent).Append('>');
                result.Append(text[i]);
                if (hit && !hits.Contains(i + 1)) result.Append("</color>");
            }

            return result.ToString();
        }

        private void Layout()
        {
            var s = Scale;
            var pad = Mathf.Round(12 * s);
            var panelHeight = Mathf.Round(Screen.height * _height);
            var t = 1 - _slide;
            _panel = new Rect(0, Mathf.Round(-panelHeight * t * t * t), Screen.width, panelHeight);
            var rowHeight = Mathf.Round(_line + 16 * s);
            _row = new Rect(0, _panel.yMax - rowHeight, _panel.width, rowHeight);
            _prompt = new Rect(pad, _row.y + Mathf.Round(8 * s), Mathf.Round(_char * 2), _line);
            _field = new Rect(_prompt.xMax, _prompt.y, _panel.width - _prompt.xMax - pad, _line);
            _view = new Rect(pad, _panel.y + Mathf.Round(8 * s), _panel.width - pad * 2, _row.y - _panel.y - Mathf.Round(14 * s));
            _grip = new Rect(0, _panel.yMax - Mathf.Round(6 * s), _panel.width, Mathf.Round(12 * s));
            LayoutEntries(s);
            LayoutPopup(s, pad);
            LayoutTargets(s);
        }

        private void LayoutEntries(float s)
        {
            _total = 0;
            foreach (var entry in _entries)
            {
                if (!Mathf.Approximately(entry.Width, _view.width))
                {
                    entry.Shown = Shown(entry);
                    entry.Height = Mathf.Ceil(_text.CalcHeight(new GUIContent(entry.Shown), _view.width));
                    entry.Width = _view.width;
                    if (entry.Fresh && _scroll > 0) _scroll += entry.Height + Gap(entry, s);
                    entry.Fresh = false;
                }

                _total += Gap(entry, s) + entry.Height;
            }

            var max = Mathf.Max(0, _total - _view.height);
            _scroll = Mathf.Clamp(_scroll, 0, max);

            _visible.Clear();
            var y = _view.yMax - _total + _scroll;
            foreach (var entry in _entries)
            {
                y += Gap(entry, s);
                if (y + entry.Height > _view.y && y < _view.yMax)
                    _visible.Add((new Rect(_view.x, y, _view.width, entry.Height), entry));
                y += entry.Height;
            }

            _track = _thumb = Rect.zero;
            if (max <= 0) return;
            var size = Mathf.Max(24 * s, _view.height * _view.height / _total);
            var x = _panel.width - Mathf.Round(8 * s);
            _track = new Rect(x - Mathf.Round(4 * s), _view.y, Mathf.Round(12 * s), _view.height);
            _thumb = new Rect(x, Mathf.Round(_view.y + (_view.height - size) * (1 - _scroll / max)), Mathf.Round(4 * s), size);
        }

        private void LayoutPopup(float s, float pad)
        {
            _rows.Clear();
            _popup = _hintRect = Rect.zero;
            if (!_open || _dismissed) return;

            var items = _cycle ?? _suggestions;
            var hint = _cycle == null ? _hint : null;
            if (items.Count == 0 && hint == null) return;

            var rowHeight = Mathf.Round(_line + 6 * s);
            var inner = Mathf.Round(10 * s);
            var room = _row.y - Mathf.Round(18 * s) - Mathf.Max(0, _panel.y) - (hint != null ? rowHeight : 0);
            var shown = Mathf.Clamp(Mathf.FloorToInt(room / rowHeight), 1, Mathf.Max(1, items.Count));
            shown = Mathf.Min(shown, items.Count);
            _firstRow = _cycle != null && _cycleIndex >= shown ? _cycleIndex - shown + 1 : 0;

            var width = Mathf.Min(Mathf.Ceil(PopupTextWidth(items, hint)) + inner * 2, _panel.width - _field.x + inner - pad);
            var popupHeight = (shown + (hint != null ? 1 : 0)) * rowHeight + Mathf.Round(8 * s);
            _popup = new Rect(_field.x - inner, _row.y - popupHeight - Mathf.Round(6 * s), width, popupHeight);

            var y = _popup.y + Mathf.Round(4 * s);
            if (hint != null)
            {
                _hintRect = new Rect(_popup.x + inner, y + Mathf.Round(3 * s), width - inner * 2, _line);
                y += rowHeight;
            }

            for (var i = 0; i < shown; i++, y += rowHeight)
                _rows.Add(new Rect(_popup.x, y, _popup.width, rowHeight));
        }

        private float PopupTextWidth(List<Suggestion> items, string hint)
        {
            if (ReferenceEquals(items, _measuredItems) && hint == _measuredHint && Mathf.Approximately(_styleScale, _measuredScale))
                return _measuredWidth;

            var width = hint != null ? _single.CalcSize(new GUIContent(hint)).x : 0;
            foreach (var item in items) width = Mathf.Max(width, _single.CalcSize(new GUIContent(item.Label)).x);
            _measuredItems = items;
            _measuredHint = hint;
            _measuredScale = _styleScale;
            return _measuredWidth = width;
        }

        private void LayoutTargets(float s)
        {
            _labels.Clear();
            if (_pending == null || !_open) return;
            var camera = Camera.main;
            for (var i = 0; i < _pending.Targets.Count; i++)
            {
                var target = _pending.Targets[i];
                var point = camera != null && target != null ? camera.WorldToScreenPoint(TopOf(target)) : Vector3.back;
                if (point.z <= 0)
                {
                    _labels.Add(Rect.zero);
                    continue;
                }

                var digits = (i + 1).ToString().Length;
                var size = Mathf.Round(_line + 8 * s);
                var width = Mathf.Max(size, Mathf.Round(_char * digits + 16 * s));
                _labels.Add(new Rect(Mathf.Round(point.x - width / 2), Mathf.Round(Screen.height - point.y - size - 6 * s), width, size));
            }
        }

        private void DrawPanel()
        {
            var s = Scale;
            var mouse = Event.current.mousePosition;
            Fill(_panel, background);

            GUI.BeginClip(_view);
            foreach (var (rect, entry) in _visible)
            {
                var local = new Rect(rect.x - _view.x, rect.y - _view.y, rect.width, rect.height);
                if (entry.Trace != null && rect.Contains(mouse) && !_popup.Contains(mouse))
                    Fill(new Rect(local.x, local.y - Mathf.Round(s), local.width, local.height + Mathf.Round(2 * s)), new Color(1, 1, 1, 0.04f), Mathf.Round(3 * s));
                _text.normal.textColor = ColorOf(entry.Kind);
                GUI.Label(local, entry.Shown, _text);
            }

            GUI.EndClip();

            if (_thumb.width > 0)
                Fill(_thumb, new Color(dimColor.r, dimColor.g, dimColor.b, _dragging ? 0.8f : 0.4f), _thumb.width / 2);

            Fill(_row, Lift(background, 0.035f));
            Fill(new Rect(0, _row.y, _row.width, Mathf.Max(1, Mathf.Round(s))), Lift(background, 0.09f));
            Label(_prompt, _pending != null ? "#" : ">", accentColor);
            if (_input.Length == 0)
                Label(_field, _pending != null ? $"Pick 1 to {_pending.Targets.Count}, all, or press Esc" : "Type a command", dimColor);

            var grip = Mathf.Round(36 * s);
            Fill(new Rect(Mathf.Round((_panel.width - grip) / 2), _panel.yMax - Mathf.Round(5 * s), grip, Mathf.Max(2, Mathf.Round(2 * s))),
                new Color(dimColor.r, dimColor.g, dimColor.b, _resizing ? 0.9f : 0.45f), s);
        }

        private void DrawOverlay()
        {
            var s = Scale;
            var mouse = Event.current.mousePosition;
            if (_popup.width > 0)
            {
                var radius = Mathf.Round(4 * s);
                var face = Lift(background, 0.06f);
                face.a = Mathf.Max(face.a, 0.98f);
                Fill(_popup, face, radius);
                Border(_popup, Lift(background, 0.15f), Mathf.Max(1, Mathf.Round(s)), radius);
                if (_hintRect.width > 0) Label(_hintRect, _hint, textColor);

                var items = _cycle ?? _suggestions;
                var inner = Mathf.Round(10 * s);
                for (var i = 0; i < _rows.Count; i++)
                {
                    var row = _rows[i];
                    var selected = _cycle != null && _firstRow + i == _cycleIndex;
                    if (selected || row.Contains(mouse))
                        Fill(new Rect(row.x + Mathf.Round(3 * s), row.y, row.width - Mathf.Round(6 * s), row.height),
                            new Color(accentColor.r, accentColor.g, accentColor.b, selected ? 0.22f : 0.08f), Mathf.Round(3 * s));
                    Label(new Rect(row.x + inner, row.y + Mathf.Round(3 * s), row.width - inner * 2, _line), items[_firstRow + i].Label, textColor);
                }
            }

            var ink = background;
            ink.a = 1;
            _single.alignment = TextAnchor.MiddleCenter;
            for (var i = 0; i < _labels.Count; i++)
            {
                var rect = _labels[i];
                if (rect.width <= 0) continue;
                Fill(rect, rect.Contains(mouse) ? Lift(accentColor, 0.25f) : accentColor, rect.height / 2);
                Label(rect, (i + 1).ToString(), ink);
            }

            _single.alignment = TextAnchor.UpperLeft;
        }

        private void Styles()
        {
            var s = Scale;
            if (_text != null && Mathf.Approximately(s, _styleScale)) return;
            _styleScale = s;
            _text = new GUIStyle
            {
                font = font,
                fontSize = Mathf.RoundToInt(fontSize * s),
                richText = true,
                wordWrap = true,
                clipping = TextClipping.Clip
            };
            _single = new GUIStyle(_text) { wordWrap = false };
            _fieldStyle = new GUIStyle(_single) { richText = false };
            _fieldStyle.normal.textColor = _fieldStyle.hover.textColor = textColor;
            _fieldStyle.focused.textColor = _fieldStyle.active.textColor = textColor;
            _line = Mathf.Ceil(Mathf.Max(_single.lineHeight, _single.CalcSize(new GUIContent("Ag")).y));
            _char = _single.CalcSize(new GUIContent("M")).x;
            foreach (var entry in _entries) entry.Width = -1;
        }

        private string Shown(Entry entry)
        {
            var text = new StringBuilder();
            if (showTimestamps) text.Append(Paint(entry.Time + "  ", dimColor));
            if (entry.Kind == Kind.Input) text.Append("> ");
            text.Append(entry.Text);
            if (entry.Count > 1) text.Append(Paint("  ×" + entry.Count, dimColor));
            if (entry.Expanded && entry.Trace != null) text.Append('\n').Append(Paint(entry.Trace, dimColor));
            return text.ToString();
        }

        private void Drag(float y)
        {
            var max = Mathf.Max(0, _total - _view.height);
            var along = Mathf.InverseLerp(_view.y + _thumb.height / 2, _view.yMax - _thumb.height / 2, y);
            _scroll = (1 - along) * max;
        }

        private Color ColorOf(Kind kind) => kind switch
        {
            Kind.Input => accentColor,
            Kind.Log => logColor,
            Kind.Warning => warningColor,
            Kind.Error => errorColor,
            _ => textColor
        };

        private void Label(Rect rect, string text, Color color)
        {
            _single.normal.textColor = color;
            GUI.Label(rect, text, _single);
        }

        private static float Gap(Entry entry, float s) => Mathf.Round((entry.Kind == Kind.Input ? 8 : 2) * s);

        private static Vector3 TopOf(Component target)
        {
            var renderer = target.GetComponentInChildren<Renderer>();
            if (renderer == null) return target.transform.position;
            var bounds = renderer.bounds;
            return new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
        }

        private static Color Lift(Color color, float amount)
        {
            var lifted = Color.Lerp(color, Color.white, amount);
            lifted.a = color.a;
            return lifted;
        }

        private static string Paint(string text, Color color) => $"<color=#{ColorUtility.ToHtmlStringRGBA(color)}>{text}</color>";

        private static void Fill(Rect rect, Color color, float radius = 0) =>
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, color, 0, radius);

        private static void Border(Rect rect, Color color, float width, float radius) =>
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, color, width, radius);
    }
}
