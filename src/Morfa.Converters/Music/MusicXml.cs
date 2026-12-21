// MusicXML 4.0 (partwise) from a MIDI song: one part, measures by the time signature, notes with pitch, duration
// and type, rests for the gaps, chords for notes starting together.

using System.Text;
using System.Xml.Linq;

namespace Morfa.Converters.Music;

internal static class MusicXml
{
    private static readonly string[] Steps = ["C", "C", "D", "D", "E", "F", "F", "G", "G", "A", "A", "B"];
    private static readonly int[] Alters = [0, 1, 0, 1, 0, 0, 1, 0, 1, 0, 1, 0];

    /// <summary>Most measures written; a runaway MIDI (a stuck note) must not write forever.</summary>
    public const int MaxMeasures = 20_000;

    public static string Write(MidiSong song)
    {
        var root = new XElement("score-partwise", new XAttribute("version", "4.0"),
            new XElement("work", new XElement("work-title", song.Title.Length > 0 ? song.Title : "MIDI")),
            new XElement("part-list", new XElement("score-part", new XAttribute("id", "P1"),
                new XElement("part-name", "Music"))),
            new XElement("part", new XAttribute("id", "P1"), Measures(song)));
        var text = new StringBuilder();
        text.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n");
        text.Append("<!DOCTYPE score-partwise PUBLIC \"-//Recordare//DTD MusicXML 4.0 Partwise//EN\" \"http://www.musicxml.org/dtds/partwise.dtd\">\n");
        text.Append(root);
        return text.ToString();
    }

    private static IEnumerable<XElement> Measures(MidiSong song)
    {
        var divisions = song.Division;
        var signatures = song.TimeSignatures.OrderBy(s => s.Tick).ToList();
        var signature = 0;
        var measureTicks = TicksOf(signatures[0], divisions);
        var notes = song.Notes.OrderBy(n => n.Start).ThenBy(n => n.Pitch).ToList();
        var index = 0;
        for (var number = 1; index < notes.Count && number <= MaxMeasures; number++)
        {
            var measureStart = (number - 1) * measureTicks;
            // A change that begins here starts this measure, with its own length.
            while (signature + 1 < signatures.Count && signatures[signature + 1].Tick <= measureStart && number > 1)
            {
                signature++;
                measureTicks = TicksOf(signatures[signature], divisions);
                measureStart = (number - 1) * measureTicks;
            }
            var measureEnd = measureStart + measureTicks;
            var measure = new XElement("measure", new XAttribute("number", number));
            if (number == 1)
            {
                measure.Add(new XElement("attributes",
                    new XElement("divisions", divisions),
                    new XElement("key", new XElement("fifths", song.KeyFifths),
                        new XElement("mode", song.MinorKey ? "minor" : "major")),
                    new XElement("time", new XElement("beats", signatures[0].Numerator),
                        new XElement("beat-type", signatures[0].Denominator)),
                    new XElement("clef", new XElement("sign", "G"), new XElement("line", 2))));
            }
            var position = measureStart;
            while (index < notes.Count && notes[index].Start < measureEnd)
            {
                var start = Math.Max(measureStart, notes[index].Start);
                if (start > position)
                {
                    measure.Add(Rest(start - position));
                    position = start;
                }
                var first = true;
                while (index < notes.Count && Math.Max(measureStart, notes[index].Start) == start && notes[index].Start < measureEnd)
                {
                    var note = notes[index++];
                    var duration = Math.Max(1, Math.Min(note.Duration, measureEnd - start));
                    measure.Add(Note(note.Pitch, duration, divisions, first));
                    position = Math.Max(position, start + duration);
                    first = false;
                }
            }
            if (position < measureEnd)
                measure.Add(Rest(measureEnd - position));
            yield return measure;
        }
    }

    private static long TicksOf(MidiTimeSignature signature, int divisions) =>
        Math.Max(1, (long)signature.Numerator * divisions * 4 / Math.Max(1, signature.Denominator));

    private static XElement Rest(long duration) =>
        new("note", new XElement("rest"), new XElement("duration", duration));

    private static XElement Note(int pitch, long duration, int divisions, bool first)
    {
        var step = pitch % 12;
        var note = new XElement("note");
        if (!first)
            note.Add(new XElement("chord"));
        note.Add(new XElement("pitch",
            new XElement("step", Steps[step]),
            Alters[step] == 0 ? null : new XElement("alter", Alters[step]),
            new XElement("octave", pitch / 12 - 1)));
        note.Add(new XElement("duration", duration));
        if (TypeOf(duration, divisions) is { } type)
            note.Add(new XElement("type", type));
        return note;
    }

    /// <summary>The MusicXML note type for a duration, or null when it has no plain name.</summary>
    private static string? TypeOf(long duration, int divisions)
    {
        var quarters = duration / (double)divisions;
        return quarters switch
        {
            4 => "whole",
            3 => "half", // dotted half
            2 => "half",
            1.5 => "quarter", // dotted quarter
            1 => "quarter",
            0.75 => "eighth", // dotted eighth
            0.5 => "eighth",
            0.375 => "16th", // dotted 16th
            0.25 => "16th",
            0.125 => "32nd",
            _ => null,
        };
    }
}
