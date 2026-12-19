// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced v4 UI 动效）
// 只使用 Avalonia 自带的合成层动画：Opacity 与 TranslateTransform.Y。
// 每段动效运行一次后结束，无常驻计时器、无循环；GuiMotion.Enabled = false 时直接落到终态。

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;

namespace RePKG.Gui.Views
{
    /// <summary>全局动效总开关：默认开启；设为 false 时页面立即显示终态（无头测试 / 极低配机器）。</summary>
    public static class GuiMotion
    {
        public static bool Enabled { get; set; } = true;
    }

    internal static class PageMotion
    {
        // 时长全部 ≤ 200ms：进入 170 / 首次 200 / 指挥栏 140 / 弹层 140 / 预览 130 / 按钮 90–110 / 进度 160。
        internal const int ModuleEnterMilliseconds = 170;
        internal const int FirstEnterMilliseconds = 200;
        internal const int FlyoutMilliseconds = 140;
        internal const int PreviewFadeMilliseconds = 130;
        private const double ModuleRisePixels = 6d;
        private const double FlyoutRisePixels = 4d;

        private sealed class MotionState
        {
            public CancellationTokenSource? Cancellation;
        }

        private static readonly ConditionalWeakTable<Visual, MotionState> States = new();
        private static CancellationTokenSource? _currentPage;
        private static readonly CubicEaseOut EaseOut = new();
        private static readonly LinearEasing Linear = new();

        private static bool CanAnimate => GuiMotion.Enabled && global::Avalonia.Application.Current != null;

        private static (MotionState State, CancellationTokenSource Token) Begin(Visual target)
        {
            var state = States.GetOrCreateValue(target);
            var previous = state.Cancellation;
            previous?.Cancel();
            var token = new CancellationTokenSource();
            state.Cancellation = token;
            return (state, token);
        }

        private static Animation TwoKeyFrames(AvaloniaProperty property, object from, object to, int durationMilliseconds, Easing easing)
        {
            return new Animation
            {
                Duration = TimeSpan.FromMilliseconds(durationMilliseconds),
                Easing = easing,
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0d), Setters = { new Setter(property, from) } },
                    new KeyFrame { Cue = new Cue(1d), Setters = { new Setter(property, to) } }
                }
            };
        }

        private static TranslateTransform EnsureTranslate(Visual target)
        {
            if (target.RenderTransform is TranslateTransform existing)
                return existing;
            var transform = new TranslateTransform();
            target.RenderTransform = transform;
            return transform;
        }

        /// <summary>模块进入：Opacity 0→1 + TranslateY 6→0 px，170ms（首次 200ms）CubicEaseOut。</summary>
        /// <remarks>出页由 IsVisible 即时隐藏，不播退场，避免两页叠加重绘；返回前取消该页旧动画。</remarks>
        public static async void PlayEnter(Visual? page, int durationMilliseconds = ModuleEnterMilliseconds, double risePixels = ModuleRisePixels)
        {
            if (page == null)
                return;

            // 任意时刻只允许一个模块进入动画在跑，连续切换不会叠帧。
            _currentPage?.Cancel();
            var (state, token) = Begin(page);
            _currentPage = token;
            var transform = EnsureTranslate(page);

            if (!CanAnimate || durationMilliseconds <= 0)
            {
                page.Opacity = 1d;
                transform.Y = 0d;
                if (ReferenceEquals(state.Cancellation, token))
                    state.Cancellation = null;
                if (ReferenceEquals(_currentPage, token))
                    _currentPage = null;
                token.Dispose();
                return;
            }

            page.Opacity = 0d;
            transform.Y = risePixels;
            try
            {
                var fade = TwoKeyFrames(Visual.OpacityProperty, 0d, 1d, durationMilliseconds, EaseOut);
                var move = TwoKeyFrames(TranslateTransform.YProperty, risePixels, 0d, durationMilliseconds, EaseOut);
                await Task.WhenAll(
                    fade.RunAsync(page, token.Token),
                    move.RunAsync(transform, token.Token)).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                // 被下一次切换取代：旧页保持隐藏，不写回旧状态。
            }
            catch (Exception)
            {
                // 动画是纯装饰：任何渲染层异常都不能阻断页面显示。
            }
            finally
            {
                if (ReferenceEquals(state.Cancellation, token))
                {
                    state.Cancellation = null;
                    page.Opacity = 1d;
                    transform.Y = 0d;
                }
                if (ReferenceEquals(_currentPage, token))
                    _currentPage = null;
                token.Dispose();
            }
        }

        /// <summary>预览图/文本切换：新内容纯透明度 0→1，130ms Linear；旧内容直接换源不淡出。</summary>
        public static async void FadeIn(Visual? target, int durationMilliseconds = PreviewFadeMilliseconds)
        {
            if (target == null)
                return;

            var (state, token) = Begin(target);
            if (!CanAnimate || durationMilliseconds <= 0)
            {
                target.Opacity = 1d;
                if (ReferenceEquals(state.Cancellation, token))
                    state.Cancellation = null;
                token.Dispose();
                return;
            }

            target.Opacity = 0d;
            try
            {
                var fade = TwoKeyFrames(Visual.OpacityProperty, 0d, 1d, durationMilliseconds, Linear);
                await fade.RunAsync(target, token.Token).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
            }
            finally
            {
                if (ReferenceEquals(state.Cancellation, token))
                {
                    state.Cancellation = null;
                    target.Opacity = 1d;
                }
                token.Dispose();
            }
        }

        /// <summary>给预览选项、+ 菜单、添加素材三个 Flyout 接入打开过渡。</summary>
        public static void AttachFlyout(FlyoutBase? flyout)
        {
            if (flyout is not PopupFlyoutBase popupFlyout)
                return;

            popupFlyout.Opened += (_, _) => PlayFlyout(popupFlyout.Popup?.Child);
        }

        /// <summary>Flyout 打开：Opacity 0→1 + TranslateY 4→0 px，140ms CubicEaseOut，只作用于弹层内容。</summary>
        private static async void PlayFlyout(Visual? presenter)
        {
            if (presenter == null)
                return;

            var (state, token) = Begin(presenter);
            var transform = EnsureTranslate(presenter);
            if (!CanAnimate)
            {
                presenter.Opacity = 1d;
                transform.Y = 0d;
                if (ReferenceEquals(state.Cancellation, token))
                    state.Cancellation = null;
                token.Dispose();
                return;
            }

            presenter.Opacity = 0d;
            transform.Y = FlyoutRisePixels;
            try
            {
                var fade = TwoKeyFrames(Visual.OpacityProperty, 0d, 1d, FlyoutMilliseconds, EaseOut);
                var move = TwoKeyFrames(TranslateTransform.YProperty, FlyoutRisePixels, 0d, FlyoutMilliseconds, EaseOut);
                await Task.WhenAll(
                    fade.RunAsync(presenter, token.Token),
                    move.RunAsync(transform, token.Token)).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
            }
            finally
            {
                if (ReferenceEquals(state.Cancellation, token))
                {
                    state.Cancellation = null;
                    presenter.Opacity = 1d;
                    transform.Y = 0d;
                }
                token.Dispose();
            }
        }
    }
}
