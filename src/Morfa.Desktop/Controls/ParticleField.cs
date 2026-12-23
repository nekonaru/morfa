// A short burst of confetti: each particle leaves the origin in a random direction, falls under gravity and fades
// out over its life. Pure state, so the shape of the burst is tested without a screen.

namespace Morfa.Desktop.Controls;

internal sealed class ParticleField
{
    public readonly record struct Particle(double X, double Y, double VelocityX, double VelocityY,
        double Age, double Life, double Size, int Colour);

    /// <summary>Most particles alive at once; a burst never grows past it.</summary>
    public const int MaxParticles = 64;

    /// <summary>Downward pull, in pixels per second squared.</summary>
    private const double Gravity = 420;

    private readonly List<Particle> _particles = [];

    public IReadOnlyList<Particle> Particles => _particles;

    public bool IsEmpty => _particles.Count == 0;

    /// <summary>Starts <paramref name="count"/> particles at (x, y), keeping the total bounded.</summary>
    public void Burst(double x, double y, Random random, int count = 20)
    {
        count = Math.Clamp(count, 0, MaxParticles - _particles.Count);
        for (var i = 0; i < count; i++)
        {
            var angle = random.NextDouble() * Math.PI * 2;
            var speed = 60 + random.NextDouble() * 150;
            _particles.Add(new Particle(x, y, Math.Cos(angle) * speed, Math.Sin(angle) * speed - 70,
                0, 0.45 + random.NextDouble() * 0.35, 2 + random.NextDouble() * 3, random.Next(6)));
        }
    }

    /// <summary>Moves and ages every particle by <paramref name="seconds"/>, dropping the dead ones.</summary>
    public void Step(double seconds)
    {
        if (seconds <= 0)
            return;
        for (var i = _particles.Count - 1; i >= 0; i--)
        {
            var particle = _particles[i];
            var age = particle.Age + seconds;
            if (age >= particle.Life)
            {
                _particles.RemoveAt(i);
                continue;
            }
            _particles[i] = particle with
            {
                X = particle.X + particle.VelocityX * seconds,
                Y = particle.Y + particle.VelocityY * seconds + Gravity * seconds * seconds / 2,
                VelocityY = particle.VelocityY + Gravity * seconds,
                Age = age,
            };
        }
    }

    public void Clear() => _particles.Clear();
}
