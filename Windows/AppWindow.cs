using System.Windows;
using System.Windows.Input;

namespace CorpChatApp.Windows
{
    public class AppWindow : Window
    {
        public static readonly DependencyProperty CaptionLeadingContentProperty = DependencyProperty.Register(
            nameof(CaptionLeadingContent), typeof(object), typeof(AppWindow));

        public static readonly DependencyProperty CaptionActionsProperty = DependencyProperty.Register(
            nameof(CaptionActions), typeof(object), typeof(AppWindow));

        public static readonly DependencyProperty IsCaptionLockedProperty = DependencyProperty.Register(
            nameof(IsCaptionLocked), typeof(bool), typeof(AppWindow),
            new PropertyMetadata(false, (window, change) => CommandManager.InvalidateRequerySuggested()));

        public static readonly DependencyProperty ShowCaptionProperty = DependencyProperty.Register(
            nameof(ShowCaption), typeof(bool), typeof(AppWindow), new PropertyMetadata(true));

        public AppWindow()
        {
            SetResourceReference(StyleProperty, typeof(AppWindow));
            CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand,
                (sender, e) => WindowState = WindowState.Minimized,
                (sender, e) => e.CanExecute = !IsCaptionLocked && ResizeMode != ResizeMode.NoResize));
            CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand,
                (sender, e) => WindowState = WindowState.Maximized,
                (sender, e) => e.CanExecute = !IsCaptionLocked &&
                    (ResizeMode == ResizeMode.CanResize || ResizeMode == ResizeMode.CanResizeWithGrip)));
            CommandBindings.Add(new CommandBinding(SystemCommands.RestoreWindowCommand,
                (sender, e) => WindowState = WindowState.Normal,
                (sender, e) => e.CanExecute = !IsCaptionLocked && WindowState != WindowState.Normal));
            CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand,
                (sender, e) => Close(), (sender, e) => e.CanExecute = !IsCaptionLocked));
        }

        public object CaptionLeadingContent
        {
            get => GetValue(CaptionLeadingContentProperty);
            set => SetValue(CaptionLeadingContentProperty, value);
        }

        public object CaptionActions
        {
            get => GetValue(CaptionActionsProperty);
            set => SetValue(CaptionActionsProperty, value);
        }

        public bool IsCaptionLocked
        {
            get => (bool)GetValue(IsCaptionLockedProperty);
            set => SetValue(IsCaptionLockedProperty, value);
        }

        public bool ShowCaption
        {
            get => (bool)GetValue(ShowCaptionProperty);
            set => SetValue(ShowCaptionProperty, value);
        }
    }
}
