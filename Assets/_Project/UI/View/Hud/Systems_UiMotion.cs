using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace PoFootball.Views
{
    /// <summary>
    /// GPU-composited UI micro-interaction helper (#4, #5, #6, #7, #9).
    /// Strictly animates ONLY transform (translate / scale) and opacity via UI Toolkit's
    /// compositor transition pipeline. Never reads or writes layout-thrashing properties
    /// (width, height, top, left, margin, padding, worldBound) during animations.
    /// </summary>
    internal static class Systems_UiMotion
    {
        private static readonly List<StylePropertyName> CompositedProps = new List<StylePropertyName>
        {
            new StylePropertyName("opacity"),
            new StylePropertyName("translate"),
            new StylePropertyName("scale")
        };

        private static readonly List<StylePropertyName> ScaleProp = new List<StylePropertyName>
        {
            new StylePropertyName("scale")
        };

        private static readonly List<TimeValue> FastDuration = new List<TimeValue>
        {
            new TimeValue(0.14f, TimeUnit.Second)
        };

        private static readonly List<TimeValue> SmoothDuration = new List<TimeValue>
        {
            new TimeValue(0.22f, TimeUnit.Second)
        };

        private static readonly List<EasingFunction> EaseOut = new List<EasingFunction>
        {
            new EasingFunction(EasingMode.EaseOutCubic)
        };

        internal static void EnableCompositedTransitions(VisualElement element, bool fast = false)
        {
            if (element == null)
            {
                return;
            }

            element.style.transitionProperty = new StyleList<StylePropertyName>(CompositedProps);
            element.style.transitionDuration = new StyleList<TimeValue>(fast ? FastDuration : SmoothDuration);
            element.style.transitionTimingFunction = new StyleList<EasingFunction>(EaseOut);
        }

        /// <summary>
        /// Configures a progress/probability fill bar to animate strictly via scaleX
        /// from the left edge — zero layout width mutations during live updates (#9).
        /// </summary>
        internal static void ConfigureScaleXBar(VisualElement fill)
        {
            if (fill == null)
            {
                return;
            }

            fill.style.width = Length.Percent(100f);
            fill.style.transformOrigin = new TransformOrigin(Length.Percent(0f), Length.Percent(50f));
            fill.style.transitionProperty = new StyleList<StylePropertyName>(ScaleProp);
            fill.style.transitionDuration = new StyleList<TimeValue>(FastDuration);
            fill.style.transitionTimingFunction = new StyleList<EasingFunction>(EaseOut);
        }

        internal static void SetScaleX(VisualElement fill, float fraction)
        {
            if (fill == null)
            {
                return;
            }

            fill.style.scale = new Scale(new Vector2(Mathf.Clamp01(fraction), 1f));
        }

        /// <summary>
        /// Attaches tactile GPU-composited press detent (scale 0.96) and hover/focus
        /// lift (translateY -2) to any interactive button (#5).
        /// </summary>
        internal static void AttachButtonMicroInteraction(Button button)
        {
            if (button == null)
            {
                return;
            }

            EnableCompositedTransitions(button, fast: true);

            button.RegisterCallback<PointerDownEvent>(_ =>
            {
                button.style.scale = new Scale(new Vector2(0.96f, 0.96f));
            }, TrickleDown.TrickleDown);

            button.RegisterCallback<PointerUpEvent>(_ =>
            {
                button.style.scale = new Scale(Vector2.one);
            }, TrickleDown.TrickleDown);

            button.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                button.style.scale = new Scale(Vector2.one);
                button.style.translate = new Translate(0f, 0f);
            });

            button.RegisterCallback<PointerEnterEvent>(_ =>
            {
                button.style.translate = new Translate(0f, -2f);
            });

            button.RegisterCallback<FocusInEvent>(_ =>
            {
                button.style.translate = new Translate(0f, -2f);
            });

            button.RegisterCallback<FocusOutEvent>(_ =>
            {
                button.style.translate = new Translate(0f, 0f);
                button.style.scale = new Scale(Vector2.one);
            });
        }

        /// <summary>
        /// Triggers a one-shot GPU scale pop (e.g. score change or big play highlight).
        /// </summary>
        internal static void PulseScale(VisualElement element, float peakScale = 1.16f)
        {
            if (element == null)
            {
                return;
            }

            EnableCompositedTransitions(element, fast: true);
            element.style.scale = new Scale(new Vector2(peakScale, peakScale));
            element.schedule.Execute(() =>
            {
                element.style.scale = new Scale(Vector2.one);
            }).StartingIn(140);
        }

        /// <summary>
        /// Staggered GPU entrance (translateY + opacity) with zero layout mutation (#7).
        /// </summary>
        internal static void EntranceSlideUp(VisualElement element, float offsetY = 14f, long delayMs = 0)
        {
            if (element == null)
            {
                return;
            }

            element.style.opacity = 0f;
            element.style.translate = new Translate(0f, offsetY);
            EnableCompositedTransitions(element, fast: false);

            element.schedule.Execute(() =>
            {
                element.style.opacity = 1f;
                element.style.translate = new Translate(0f, 0f);
            }).StartingIn(delayMs + 16);
        }
    }
}
