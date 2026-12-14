// GPL-3.0-only with the Puck linking exception. See LICENSE and PUCK-EXCEPTION.txt.
using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace PuckControl
{
    /// <summary>Puck's slider with an adjacent number box. Forms read the draft on Apply.
    /// Toolbar edits commit on Enter, focus loss or release, so one drag takes one undo.</summary>
    internal sealed class NumberControl : VisualElement
    {
        public readonly TextField Field;
        readonly SliderInt slider;
        readonly int scale, decimals;
        readonly bool longTimer;
        readonly Action<float> commit;
        int saved;
        bool typing, dragging;
        public bool Editing => typing || dragging;

        public NumberControl(string id, string unit, float value, float min, float max, int decimals, Action<float> commit = null)
        {
            this.commit = commit;
            this.decimals = decimals;
            // Integer ticks keep the thumb and the printed value on the same precision.
            scale = Mathf.RoundToInt(Mathf.Pow(10, decimals));
            longTimer = unit == "s" && max >= 3000;
            saved = Mathf.RoundToInt(value * scale);
            style.flexDirection = FlexDirection.Row;
            style.alignItems = Align.Center;
            style.flexGrow = 1;
            style.flexBasis = 0;
            style.minWidth = 0;
            Field = new TextField { name = id, value = Format(saved), maxLength = 16 };
            Field.style.width = commit == null ? 112 : 86;
            Field.style.flexShrink = 0;
            Field.style.height = 42;
            Field.style.marginLeft = Field.style.marginRight = Field.style.marginTop = Field.style.marginBottom = 0;
            Add(Field);
            var box = Field.Q("unity-text-input");
            box.style.backgroundColor = Menu.Input;
            box.style.color = Menu.Ink;
            box.style.fontSize = 24;
            box.style.unityTextAlign = TextAnchor.MiddleCenter;
            box.style.paddingLeft = box.style.paddingRight = 4;
            box.style.overflow = Overflow.Hidden;
            Menu.NoBorder(box);
            box.style.borderBottomWidth = 2;
            box.style.borderBottomColor = Menu.Row;
            Field.RegisterCallback<FocusInEvent>(_ => { typing = true; box.style.borderBottomColor = Menu.Ink; });
            Field.RegisterCallback<FocusOutEvent>(_ =>
            {
                typing = false;
                box.style.borderBottomColor = Menu.Row;
                if (commit != null && !dragging) Commit();
            });
            var suffix = Menu.Text(this, 21, Menu.Dim);
            suffix.text = unit;
            suffix.style.marginBottom = 0;
            suffix.style.marginLeft = 8;
            suffix.style.width = commit == null ? 60 : unit == "s" ? 20 : 58;
            slider = new SliderInt(Position(Mathf.RoundToInt(min * scale)), Position(Mathf.RoundToInt(max * scale))) { name = id + "-slider" };
            slider.style.flexGrow = 1;
            slider.style.height = 42;
            slider.style.flexBasis = 0;
            slider.style.minWidth = 0;
            slider.style.marginLeft = slider.style.marginRight = 0;
            slider.style.backgroundColor = Menu.Row;
            slider.SetValueWithoutNotify(Position(saved));
            Add(slider);

            Field.RegisterValueChangedCallback(_ =>
            {
                bool valid = Read(out int ticks);
                box.style.color = valid ? Menu.Ink : Menu.Bad;
                if (valid) slider.SetValueWithoutNotify(Position(ticks));
            });
            slider.RegisterValueChangedCallback(e =>
            {
                Field.value = Format(Ticks(e.newValue));
                if (commit != null && !dragging) Commit();
            });
            if (commit == null) return;
            Field.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
                e.StopImmediatePropagation();
                Field.Blur();
            }, TrickleDown.TrickleDown);
            slider.RegisterCallback<PointerDownEvent>(e => { if (e.button == 0) dragging = true; }, TrickleDown.TrickleDown);
            slider.RegisterCallback<PointerCaptureOutEvent>(_ =>
            {
                if (!dragging) return;
                dragging = false;
                Commit();
            }, TrickleDown.TrickleDown);
        }

        // Medal limits run to an hour. Give short courses more travel while keeping every
        // second representable, even at the far end of the track.
        int Position(int ticks) => longTimer ? Mathf.RoundToInt(10000 * Mathf.Log(1 + ticks / 30f)) : ticks;
        int Ticks(int position) => longTimer ? Mathf.RoundToInt(30 * (Mathf.Exp(position / 10000f) - 1)) : position;

        string Format(int ticks) => (ticks / (float)scale).ToString("0.###", CultureInfo.InvariantCulture);

        bool Read(out int ticks)
        {
            string text = Field.value.Trim().Replace(',', '.');
            var style = NumberStyles.AllowLeadingSign | (decimals == 0 ? NumberStyles.None : NumberStyles.AllowDecimalPoint);
            ticks = 0;
            int dot = text.IndexOf('.');
            if (dot >= 0 && text.Length - dot - 1 > decimals) return false;
            if (!float.TryParse(text, style, CultureInfo.InvariantCulture, out float v) ||
                !(v >= Ticks(slider.lowValue) / (float)scale && v <= Ticks(slider.highValue) / (float)scale)) return false;
            ticks = Mathf.RoundToInt(v * scale);
            return true;
        }

        public bool TryValue(out float value)
        {
            bool valid = Read(out int ticks);
            value = ticks / (float)scale;
            return valid;
        }

        void Commit()
        {
            bool changed = Read(out int ticks) && ticks != saved;
            if (changed) saved = ticks;
            ResetDraft();
            if (changed) commit(saved / (float)scale);
        }

        public void ResetDraft()
        {
            Field.value = Format(saved);
            slider.SetValueWithoutNotify(Position(saved));
        }

        public void SetMinimum(int min)
        {
            saved = Mathf.Max(saved, min);
            ResetDraft();
            slider.lowValue = Position(min);
        }
    }
}
