using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Spectra
{
    /// <summary>Vertical menu driven by wheel / gamepad / keyboard. Items can be buttons or value pickers (left/right).</summary>
    public class MenuList : MonoBehaviour
    {
        public class Item
        {
            public string label;
            public Func<string> value;          // null = plain button
            public Action confirm;
            public Action<int> adjust;          // -1 / +1
            public Func<bool> enabled;
            public string hint;
        }

        class Row
        {
            public RectTransform rt;
            public Image bg, bar, glow;
            public TextMeshProUGUI label, value, index;
        }

        readonly List<Item> _items = new List<Item>();
        readonly List<Row> _rows = new List<Row>();
        public int Selected { get; private set; }
        public float RowHeight = 92f;
        public float FontSize = 42f;
        public TextMeshProUGUI HintText;
        TMP_FontAsset _font, _valueFont;
        float _anim;

        public void Build(IEnumerable<Item> items, TMP_FontAsset font, TMP_FontAsset valueFont)
        {
            _font = font;
            _valueFont = valueFont;
            foreach (Transform c in transform) Destroy(c.gameObject);
            _items.Clear();
            _rows.Clear();
            _items.AddRange(items);
            var rt = (RectTransform)transform;
            for (int i = 0; i < _items.Count; i++)
            {
                var row = new Row();
                row.rt = UIKit.Rect("Row" + i, rt, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -RowHeight * (i + 1)), new Vector2(0, -RowHeight * i));
                row.glow = UIKit.Image(UIKit.Rect("Rule",row.rt,Vector2.zero,Vector2.right,new Vector2(0,1),new Vector2(0,3)), null, new Color(0.55f,0.64f,0.87f,0.20f));
                row.bg = UIKit.Image(UIKit.Stretch("Plate",row.rt,5), UIKit.Rounded, Color.clear);
                var barRt = UIKit.Box("Tick",row.rt,new Vector2(0,0.5f),new Vector2(7,0),new Vector2(6,RowHeight*0.54f));
                row.bar=UIKit.Image(barRt,null,UIKit.Accent);
                row.index=UIKit.Text(UIKit.Box("Index",row.rt,new Vector2(0,0.5f),new Vector2(49,0),new Vector2(65,RowHeight)),(i+1).ToString("00"),FontSize*0.65f,_valueFont,UIKit.Accent);
                var labelRt=UIKit.Rect("L",row.rt,Vector2.zero,Vector2.one,new Vector2(94,0),new Vector2(_items[i].value==null ? -25 : -255,0));
                row.label = labelRt.gameObject.AddComponent<TextMeshProUGUI>();
                row.label.font = _font;
                row.label.fontSize = FontSize;
                row.label.alignment = TextAlignmentOptions.MidlineLeft;
                row.label.color = UIKit.Ink;
                row.label.characterSpacing = 1.5f;
                row.label.enableAutoSizing = true;
                row.label.fontSizeMax = FontSize;
                row.label.fontSizeMin = FontSize * 0.63f;
                row.label.textWrappingMode = TextWrappingModes.NoWrap;
                row.label.raycastTarget = false;
                if (_items[i].value != null)
                {
                    var valueRt = UIKit.Rect("V", row.rt, Vector2.zero, Vector2.one, new Vector2(40, 0), new Vector2(-30, 0));
                    row.value = valueRt.gameObject.AddComponent<TextMeshProUGUI>();
                    row.value.font = _valueFont;
                    row.value.fontSize = FontSize * 0.89f;
                    row.value.textWrappingMode=TextWrappingModes.NoWrap;
                    row.value.alignment = TextAlignmentOptions.MidlineRight;
                    row.value.color = UIKit.Accent;
                    row.value.raycastTarget = false;
                }
                _rows.Add(row);
            }
            Selected = Mathf.Clamp(Selected, 0, Mathf.Max(0, _items.Count - 1));
            if (!IsEnabled(Selected)) Move(1, false);
            Refresh(true);
        }

        bool IsEnabled(int i) => i >= 0 && i < _items.Count && (_items[i].enabled == null || _items[i].enabled());

        void Move(int dir, bool sound = true)
        {
            if (_items.Count == 0) return;
            int i = Selected;
            for (int k = 0; k < _items.Count; k++)
            {
                i = (i + dir + _items.Count) % _items.Count;
                if (IsEnabled(i)) break;
            }
            if (i != Selected)
            {
                Selected = i;
                _anim = 0f;
                if (sound && AudioDirector.I) AudioDirector.I.Ui(SpectraAssets.I.uiMove, 0.6f);
            }
        }

        public void Select(int index)
        {
            Selected = Mathf.Clamp(index, 0, _items.Count - 1);
            Refresh(true);
        }

        /// <summary>Returns true when an item was confirmed this frame.</summary>
        public bool HandleInput(SpectraInput input)
        {
            if (input == null || _items.Count == 0) return false;
            if (input.NavY > 0) Move(-1);
            else if (input.NavY < 0) Move(1);
            var item = _items[Selected];
            if (input.NavX != 0 && item.adjust != null)
            {
                item.adjust(input.NavX);
                if (AudioDirector.I) AudioDirector.I.Ui(SpectraAssets.I.uiMove, 0.6f);
            }
            if (input.Confirm && IsEnabled(Selected))
            {
                if (item.confirm != null)
                {
                    if (AudioDirector.I) AudioDirector.I.Ui(SpectraAssets.I.uiSelect, 0.8f);
                    item.confirm();
                    return true;
                }
                if (item.adjust != null) item.adjust(1);
            }
            return false;
        }

        void Update() => Refresh(false);

        void Refresh(bool instant)
        {
            _anim = instant ? 1f : Mathf.Min(1f, _anim + Time.unscaledDeltaTime * 7f);

            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                bool sel = i == Selected;
                bool en = IsEnabled(i);
                float k = sel ? (instant ? 1f : _anim) : 0f;
                r.label.text = _items[i].label;
                Color activeInk=new Color(0.045f,0.043f,0.085f);
                r.label.color = en ? (sel ? activeInk : UIKit.Ink) : UIKit.InkDim;
                r.index.color = sel ? activeInk : new Color(0.57f,0.64f,0.8f);
                r.bg.color = sel ? Color.Lerp(new Color(1f,0.48f,0.21f),UIKit.Accent,k) : Color.clear;
                r.bar.color = sel ? activeInk : Color.clear;
                r.label.rectTransform.offsetMin = new Vector2(90 + 15*k, 0);
                if (r.value != null) r.value.color = sel ? activeInk : UIKit.Accent;
                if (r.value != null)
                {
                    string v = _items[i].value();
                    r.value.text = sel && _items[i].adjust != null ? $"‹  {v}  ›" : v;
                }
            }
            if (HintText != null && Selected < _items.Count) HintText.text = _items[Selected].hint ?? "";
        }
    }
}
