using CorpChatApp.Modules.Models;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace CorpChatApp.Windows
{
    public partial class BroadcastNoticeWindow : AppWindow
    {
        private static readonly TimeSpan LockDuration = TimeSpan.FromSeconds(10);
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        private readonly Stopwatch _elapsed = new Stopwatch();
        private bool _closingForExit;
        private readonly ChatMessage _message;

        internal BroadcastNoticeWindow(ChatMessage message)
        {
            InitializeComponent();
            _message = message;
            DataContext = message;
            if (message.IsFile)
            {
                NoticeText.Text = $"{message.FileName} ({message.FileSizeLabel})";
                AttachmentLinkPanel.Visibility = Visibility.Visible;
            }
            _timer.Tick += UpdateLock;
            UpdateLock(this, EventArgs.Empty);
        }

        internal bool IsLocked => IsCaptionLocked;
        internal event EventHandler Unlocked;
        internal event Action<ChatMessage> ReplyRequested;
        internal event Action<Window, ChatMessage> SaveRequested;

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            ((HwndSource)PresentationSource.FromVisual(this))?.AddHook(WindowMessage);
        }

        protected override void OnContentRendered(EventArgs e)
        {
            base.OnContentRendered(e);
            if (_elapsed.IsRunning || !IsLocked) return;

            _elapsed.Start();
            _timer.Start();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (IsLocked && !_closingForExit) e.Cancel = true;
        }

        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            if (IsLocked && WindowState != WindowState.Normal)
                WindowState = WindowState.Normal;
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (IsLocked)
                e.Handled = true;
            base.OnPreviewKeyDown(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            _timer.Stop();
            base.OnClosed(e);
        }

        internal void CloseForExit()
        {
            _closingForExit = true;
            Close();
        }

        private void UpdateLock(object sender, EventArgs e)
        {
            TimeSpan remaining = LockDuration - _elapsed.Elapsed;
            if (remaining > TimeSpan.Zero)
            {
                Countdown.Text = $"Окно разблокируется через {Math.Ceiling(remaining.TotalSeconds)} сек.";
                return;
            }

            _timer.Stop();
            IsCaptionLocked = false;
            ShowInTaskbar = true;
            NoticeContent.IsHitTestVisible = true;
            NoticeContent.Focusable = true;
            DismissButton.IsEnabled = true;
            ReplyLink.IsEnabled = true;
            AttachmentLink.IsEnabled = true;
            Countdown.Text = string.Empty;
            Unlocked?.Invoke(this, EventArgs.Empty);
        }

        private IntPtr WindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int systemCommand = 0x0112;
            const int nonClientButtonDown = 0x00A1;
            const int nonClientDoubleClick = 0x00A3;
            if (IsLocked && (message == systemCommand || message == nonClientButtonDown || message == nonClientDoubleClick))
                handled = true;
            return IntPtr.Zero;
        }

        private void Dismiss_Click(object sender, RoutedEventArgs e) => Close();

        private void Reply_Click(object sender, RoutedEventArgs e)
        {
            if (IsLocked) return;
            ReplyRequested?.Invoke(_message);
            Close();
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (!IsLocked && _message.IsFile) SaveRequested?.Invoke(this, _message);
        }
    }
}
