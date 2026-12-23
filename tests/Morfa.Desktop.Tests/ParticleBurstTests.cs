// The confetti burst: pure particle state, and the control that draws it (nothing with reduced motion).

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Morfa.Desktop.Controls;
using Morfa.Desktop.Services;

namespace Morfa.Desktop.Tests;

public class ParticleBurstTests
{
    [Fact]
    public void A_burst_spawns_bounded_particles_that_fall_and_die()
    {
        var field = new ParticleField();
        var random = new Random(1);

        field.Burst(10, 10, random);
        Assert.Equal(20, field.Particles.Count);
        field.Burst(10, 10, random, count: 200);
        Assert.Equal(ParticleField.MaxParticles, field.Particles.Count);

        var first = field.Particles[0];
        field.Step(1 / 60.0);
        var moved = field.Particles[0];
        Assert.True(moved.Y > first.Y || moved.X != first.X, "it moved");

        // Every particle is gone within its life (under a second), so no timer runs on.
        for (var i = 0; i < 120; i++)
            field.Step(1 / 60.0);
        Assert.True(field.IsEmpty);
    }

    [Fact]
    public void Stepping_a_dead_particle_removes_it()
    {
        var field = new ParticleField();
        field.Burst(0, 0, new Random(2), count: 1);
        field.Step(10);
        Assert.True(field.IsEmpty);
    }

    [AvaloniaFact]
    public void The_control_fires_on_a_true_flag_and_draws_nothing_with_reduced_motion()
    {
        var before = Motion.Enabled;
        try
        {
            Motion.Set(true);
            var burst = new ParticleBurst { Width = 100, Height = 40 };
            var window = new Window { Content = burst, Width = 200, Height = 100 };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            burst.Fire = true;

            Assert.False(burst.Field.IsEmpty);
            window.Close();

            Motion.Set(false);
            var quiet = new ParticleBurst { Width = 100, Height = 40 };
            var second = new Window { Content = quiet, Width = 200, Height = 100 };
            second.Show();
            Dispatcher.UIThread.RunJobs();
            quiet.Fire = true;
            Assert.True(quiet.Field.IsEmpty);
            second.Close();
        }
        finally
        {
            Motion.Set(before);
        }
    }
}
