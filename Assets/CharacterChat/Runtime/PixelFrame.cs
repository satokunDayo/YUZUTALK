using UnityEngine;
using UnityEngine.UIElements;

namespace CharacterChat
{
    // CSS clip-path / ::before の代わりに、角を切った枠と吹き出しの尾を描く。
    internal static class PixelFrame
    {
        static readonly CustomStyleProperty<Color> Fill = new CustomStyleProperty<Color>("--pixel-fill");
        static readonly CustomStyleProperty<Color> Border = new CustomStyleProperty<Color>("--pixel-border");
        static readonly CustomStyleProperty<float> Cut = new CustomStyleProperty<float>("--pixel-cut");
        static readonly CustomStyleProperty<float> Stroke = new CustomStyleProperty<float>("--pixel-stroke");

        public static void Attach(VisualElement element)
        {
            if (element.ClassListContains("pixel-frame-attached")) return;
            element.AddToClassList("pixel-frame-attached");
            Color fill = new Color32(15, 56, 15, 255), border = fill;
            float cut = 10, stroke = 0;
            element.RegisterCallback<CustomStyleResolvedEvent>(ev =>
            {
                if (ev.customStyle.TryGetValue(Fill, out Color f)) fill = f;
                if (ev.customStyle.TryGetValue(Border, out Color b)) border = b;
                if (ev.customStyle.TryGetValue(Cut, out float c)) cut = c;
                if (ev.customStyle.TryGetValue(Stroke, out float s)) stroke = s;
                element.MarkDirtyRepaint();
            });
            element.generateVisualContent += context =>
            {
                var rect = new Rect(0, 0, element.resolvedStyle.width, element.resolvedStyle.height);
                if (rect.width <= 0 || rect.height <= 0) return;
                Polygon(context.painter2D, rect, cut, border);
                rect = new Rect(stroke, stroke, rect.width - stroke * 2, rect.height - stroke * 2);
                if (rect.width > 0 && rect.height > 0)
                    Polygon(context.painter2D, rect, Mathf.Max(0, cut - stroke), fill);
            };
        }

        static void Polygon(Painter2D painter, Rect r, float cut, Color color)
        {
            float c = Mathf.Min(cut, Mathf.Min(r.width, r.height) / 2);
            painter.fillColor = color;
            painter.BeginPath();
            painter.MoveTo(new Vector2(r.xMin + c, r.yMin));
            painter.LineTo(new Vector2(r.xMax - c, r.yMin));
            painter.LineTo(new Vector2(r.xMax, r.yMin + c));
            painter.LineTo(new Vector2(r.xMax, r.yMax - c));
            painter.LineTo(new Vector2(r.xMax - c, r.yMax));
            painter.LineTo(new Vector2(r.xMin + c, r.yMax));
            painter.LineTo(new Vector2(r.xMin, r.yMax - c));
            painter.LineTo(new Vector2(r.xMin, r.yMin + c));
            painter.ClosePath();
            painter.Fill();
        }

        public static void Tail(VisualElement element, bool right)
        {
            element.generateVisualContent += context =>
            {
                float w = element.resolvedStyle.width, h = element.resolvedStyle.height;
                if (w <= 0 || h <= 0) return;
                var p = context.painter2D;
                p.fillColor = new Color32(155, 188, 15, 255);
                p.BeginPath();
                p.MoveTo(new Vector2(right ? 0 : w, 0));
                p.LineTo(new Vector2(right ? w : 0, h / 2));
                p.LineTo(new Vector2(right ? 0 : w, h));
                p.ClosePath();
                p.Fill();
            };
        }
    }
}
