// A small confetti burst drawn with Avalonia primitives, fired by a bound flag going true: one expressive moment
// when a conversion finishes. Nothing is drawn with reduced motion, and the animation stops by itself when the
// particles are gone (no timer runs idle).

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Morfa.Desktop.Services;

namespace Morfa.Desktop.Controls;

public sealed class ParticleBurst : Control
{
    /// <summary>Set to true to fire one burst (a new false-to-true change fires another).</summary>
    public static readonly StyledProperty<bool> FireProperty =
        AvaloniaProperty.Register<ParticleBurst, bool>(nameof(Fire));

    /// <summary>Colours of the confetti (the theme's accent family and a few warm notes).</summary>
    private static readonly Color[] Palette =
    [
        Color.Parse("#0EA5A4"), Color.Parse("#5DCAA5"), Color.Parse("#EF9F27"),
        Color.Parse("#E76F51"), Color.Parse("#6A4C93"), Color.Parse("#457B9D"),
    ];

    private readonly ParticleField _field = new();
    private DispatcherTimer? _timer;

    public bool Fire
    {
        get => GetValue(FireProperty);
        set => SetValue(FireProperty, value);
    }

    /// <summary>The particles (tests read them).</summary>
    internal ParticleField Field => _field;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FireProperty && change.GetNewValue<bool>())
            Start();
    }

    /// <summary>Fires one burst from the middle of the control, unless motion is reduced.</summary>
    internal void Start()
    {
        if (!Motion.Enabled || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;
        _field.Burst(Bounds.Width / 2, Bounds.Height * 0.65, Random.Shared);
        _timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, Tick);
        _timer.Start();
        InvalidateVisual();
    }

    private void Tick(object? sender, EventArgs e)
    {
        _field.Step(1 / 60.0);
        InvalidateVisual();
        if (_field.IsEmpty)
            _timer?.Stop();
    }

    public override void Render(DrawingContext context)
    {
        foreach (var particle in _field.Particles)
        {
            var fade = Math.Clamp(1 - particle.Age / particle.Life, 0, 1);
            var colour = Palette[particle.Colour % Palette.Length];
            var brush = new SolidColorBrush(Color.FromArgb((byte)(255 * fade), colour.R, colour.G, colour.B));
            context.FillRectangle(brush, new Rect(particle.X, particle.Y, particle.Size, particle.Size));
        }
    }
}
