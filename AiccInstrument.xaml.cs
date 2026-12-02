using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace AiccLzb;

public partial class AiccInstrument : UserControl
{
    private const int SegmentCount = 28;
    private readonly List<Rectangle> _segments = [];

    public AiccInstrument()
    {
        InitializeComponent();
        Loaded += (_, _) => BuildDistanceBar();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is INotifyPropertyChanged oldVm) oldVm.PropertyChanged -= OnViewModelChanged;
            if (e.NewValue is INotifyPropertyChanged newVm) newVm.PropertyChanged += OnViewModelChanged;
        };
    }

    private void BuildDistanceBar()
    {
        if (_segments.Count > 0) return;
        for (var index = 0; index < SegmentCount; index++)
        {
            var segment = new Rectangle
            {
                Width = 22,
                Height = 10,
                Fill = new SolidColorBrush(Color.FromRgb(35, 18, 22)),
                Opacity = 1,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(segment, 681);
            Canvas.SetTop(segment, 202 + (SegmentCount - 1 - index) * 14);
            InstrumentCanvas.Children.Add(segment);
            _segments.Add(segment);
        }
        RefreshDistanceBar();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AiccViewModel.DistanceBarFill))
            Dispatcher.Invoke(RefreshDistanceBar);

        if (DataContext is not AiccViewModel vm) return;
        if (e.PropertyName == nameof(AiccViewModel.SpeedNeedleAngle))
            Dispatcher.Invoke(() => AnimateRotation(SpeedNeedleRotation, vm.SpeedNeedleAngle));
        else if (e.PropertyName == nameof(AiccViewModel.PermittedSpeedMarkerAngle))
            Dispatcher.Invoke(() => AnimateRotation(PermittedSpeedRotation, vm.PermittedSpeedMarkerAngle));
        else if (e.PropertyName == nameof(AiccViewModel.MotorNeedleAngle))
            Dispatcher.Invoke(() => AnimateRotation(MotorNeedleRotation, vm.MotorNeedleAngle));
    }

    private static void AnimateRotation(RotateTransform rotation, double targetAngle)
    {
        var animation = new DoubleAnimation
        {
            To = targetAngle,
            Duration = TimeSpan.FromMilliseconds(220),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd
        };
        rotation.BeginAnimation(RotateTransform.AngleProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private void RefreshDistanceBar()
    {
        if (DataContext is not AiccViewModel vm || _segments.Count == 0) return;
        var litCount = (int)Math.Round(vm.DistanceBarFill * SegmentCount, MidpointRounding.AwayFromZero);
        for (var index = 0; index < _segments.Count; index++)
        {
            var lit = index < litCount;
            _segments[index].Fill = lit
                ? new SolidColorBrush(Color.FromRgb(255, 40, 62))
                : new SolidColorBrush(Color.FromRgb(35, 18, 22));
            _segments[index].Opacity = 1;
        }
    }
}
