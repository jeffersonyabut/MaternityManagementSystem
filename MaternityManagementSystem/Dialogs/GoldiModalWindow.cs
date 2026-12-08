using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace MaternityManagementSystem.Dialogs;

public abstract class GoldiModalWindow : Window
{
    public new bool? ShowDialog()
    {
        var originalOwner = Owner;
        var backdropOwner = originalOwner ?? ResolveVisibleOwner();

        if (backdropOwner is null || !backdropOwner.IsVisible)
        {
            return base.ShowDialog();
        }

        var backdrop = CreateBackdrop(backdropOwner);
        var boundsTracker = new OwnerBoundsTracker(
            backdropOwner,
            backdrop,
            this);

        try
        {
            boundsTracker.Start();
            backdrop.Show();
            Owner = backdrop;
            return base.ShowDialog();
        }
        finally
        {
            boundsTracker.Dispose();

            try
            {
                if (!IsVisible)
                {
                    Owner = originalOwner;
                }
            }
            finally
            {
                backdrop.Close();
            }
        }
    }

    private Window? ResolveVisibleOwner()
    {
        var application = Application.Current;

        if (application is null)
        {
            return null;
        }

        var activeWindow = application.Windows
            .OfType<Window>()
            .FirstOrDefault(window =>
                window != this
                && window.IsVisible
                && window.IsActive);

        if (activeWindow is not null)
        {
            return activeWindow;
        }

        return application.MainWindow is { IsVisible: true } mainWindow
            ? mainWindow
            : null;
    }

    private static Window CreateBackdrop(Window owner)
    {
        var bounds = GetOwnerBounds(owner);

        var backdropBrush = Application.Current?.TryFindResource("ModalBackdropBrush") as Brush
            ?? new SolidColorBrush(Color.FromArgb(117, 0, 0, 0));

        return new Window
        {
            Owner = owner,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = bounds.Left,
            Top = bounds.Top,
            Width = bounds.Width,
            Height = bounds.Height,
            Background = backdropBrush,
            AllowsTransparency = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            Focusable = false,
            IsHitTestVisible = true
        };
    }

    private static Rect GetOwnerBounds(Window owner)
    {
        var windowHandle = new WindowInteropHelper(owner).Handle;

        if (windowHandle != IntPtr.Zero
            && GetWindowRect(windowHandle, out var nativeBounds))
        {
            var transformFromDevice = PresentationSource.FromVisual(owner)?
                .CompositionTarget?
                .TransformFromDevice ?? Matrix.Identity;

            var topLeft = transformFromDevice.Transform(
                new Point(nativeBounds.Left, nativeBounds.Top));
            var bottomRight = transformFromDevice.Transform(
                new Point(nativeBounds.Right, nativeBounds.Bottom));

            return new Rect(topLeft, bottomRight);
        }

        return new Rect(
            owner.Left,
            owner.Top,
            owner.ActualWidth,
            owner.ActualHeight);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(
        IntPtr windowHandle,
        out NativeRect bounds);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private sealed class OwnerBoundsTracker : IDisposable
    {
        private readonly Window _owner;
        private readonly Window _backdrop;
        private readonly Window _modal;
        private DispatcherOperation? _pendingUpdate;
        private bool _isStarted;
        private bool _isDisposed;

        public OwnerBoundsTracker(
            Window owner,
            Window backdrop,
            Window modal)
        {
            _owner = owner;
            _backdrop = backdrop;
            _modal = modal;
        }

        public void Start()
        {
            if (_isStarted)
            {
                return;
            }

            _owner.LocationChanged += Owner_LocationChanged;
            _owner.SizeChanged += Owner_SizeChanged;
            _owner.StateChanged += Owner_StateChanged;
            _isStarted = true;
            UpdateBounds();
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;

            if (_isStarted)
            {
                _owner.LocationChanged -= Owner_LocationChanged;
                _owner.SizeChanged -= Owner_SizeChanged;
                _owner.StateChanged -= Owner_StateChanged;
            }

            if (_pendingUpdate?.Status == DispatcherOperationStatus.Pending)
            {
                _pendingUpdate.Abort();
            }

            _pendingUpdate = null;
        }

        private void Owner_LocationChanged(object? sender, EventArgs e)
        {
            QueueBoundsUpdate();
        }

        private void Owner_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            QueueBoundsUpdate();
        }

        private void Owner_StateChanged(object? sender, EventArgs e)
        {
            if (_owner.WindowState == WindowState.Minimized)
            {
                AbortPendingUpdate();
                MinimizeBackdropAndModal();
                return;
            }

            QueueBoundsUpdate();
        }

        private void QueueBoundsUpdate()
        {
            if (_isDisposed)
            {
                return;
            }

            if (_owner.WindowState == WindowState.Minimized)
            {
                AbortPendingUpdate();
                MinimizeBackdropAndModal();
                return;
            }

            if (_pendingUpdate?.Status == DispatcherOperationStatus.Pending)
            {
                return;
            }

            _pendingUpdate = _owner.Dispatcher.BeginInvoke(
                DispatcherPriority.Render,
                new Action(UpdateBounds));
        }

        private void UpdateBounds()
        {
            _pendingUpdate = null;

            if (_isDisposed)
            {
                return;
            }

            if (_owner.WindowState == WindowState.Minimized)
            {
                MinimizeBackdropAndModal();
                return;
            }

            var bounds = GetOwnerBounds(_owner);

            _backdrop.Left = bounds.Left;
            _backdrop.Top = bounds.Top;
            _backdrop.Width = bounds.Width;
            _backdrop.Height = bounds.Height;

            if (_backdrop.WindowState == WindowState.Minimized)
            {
                _backdrop.WindowState = WindowState.Normal;
            }

            if (_modal.WindowState == WindowState.Minimized)
            {
                _modal.WindowState = WindowState.Normal;
            }
        }

        private void MinimizeBackdropAndModal()
        {
            if (_backdrop.WindowState != WindowState.Minimized)
            {
                _backdrop.WindowState = WindowState.Minimized;
            }

            if (_modal.WindowState != WindowState.Minimized)
            {
                _modal.WindowState = WindowState.Minimized;
            }
        }

        private void AbortPendingUpdate()
        {
            if (_pendingUpdate?.Status == DispatcherOperationStatus.Pending)
            {
                _pendingUpdate.Abort();
            }

            _pendingUpdate = null;
        }
    }
}
