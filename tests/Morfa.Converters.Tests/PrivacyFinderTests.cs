// Clean: what is found on a page (e-mails, phones, cards), and the TSV the OCR writes as words.

using Morfa.Converters.Sensitive;

namespace Morfa.Converters.Tests;

public class PrivacyFinderTests
{
    private static OcrWord Word(string text, double x, double y, double width = 20, double height = 10) =>
        new(text, x, y, width, height);

    [Fact]
    public void An_email_split_over_words_is_one_box()
    {
        var words = new[] { Word("mail:", 0, 0), Word("john.doe@example.com", 30, 0, 120) };

        var boxes = PrivacyFinder.Find(words);

        var box = Assert.Single(boxes);
        Assert.Equal("email", box.Kind);
        Assert.Equal(30, box.X);
        Assert.Equal(120, box.Width);
    }

    [Fact]
    public void A_phone_number_with_separators_and_a_plus_is_found()
    {
        var boxes = PrivacyFinder.Find([Word("call", 0, 0), Word("+62", 25, 0), Word("0812-3456-7890", 45, 0, 90)]);

        var box = Assert.Single(boxes);
        Assert.Equal("phone", box.Kind);
        Assert.Equal(25, box.X);
        Assert.Equal(110, box.Width);
    }

    [Theory]
    [InlineData("4111 1111 1111 1111", true)]  // Visa test number
    [InlineData("5555 5555 5555 4444", true)]  // Mastercard test number
    [InlineData("4111 1111 1111 1112", false)] // wrong check digit
    public void Only_a_card_number_that_passes_Luhn_is_found(string text, bool found)
    {
        var boxes = PrivacyFinder.Find([Word(text, 0, 0, 100)]);
        Assert.Equal(found, boxes.Any(b => b.Kind == "card"));
    }

    [Fact]
    public void Ordinary_numbers_are_not_sensitive()
    {
        var boxes = PrivacyFinder.Find([Word("version", 0, 0), Word("2.0", 40, 0), Word("1234", 70, 0)]);
        Assert.Empty(boxes);
    }

    [Fact]
    public void Two_lines_are_kept_apart()
    {
        var boxes = PrivacyFinder.Find(
            [Word("a@b.co", 0, 0, 30), Word("c@d.co", 0, 40, 30)]);

        Assert.Equal(2, boxes.Count);
        Assert.All(boxes, box => Assert.Equal(30, box.Width));
        Assert.NotEqual(boxes[0].Y, boxes[1].Y);
    }

    [Fact]
    public void The_TSV_reader_takes_word_rows_only()
    {
        const string tsv = """
            level	page_num	block_num	par_num	line_num	word_num	left	top	width	height	conf	text
            1	1	0	0	0	0	0	0	100	100	-1	
            5	1	1	1	1	1	10	20	30	12	96	hello
            5	1	1	1	1	2	45	20	40	12	91	world@example.com
            5	1	1	1	1	3	90	20	5	12	-1	
            """;

        var words = OcrTsv.Words(tsv);

        Assert.Equal(2, words.Count);
        Assert.Equal(("hello", 10.0, 20.0), (words[0].Text, words[0].X, words[0].Y));
        Assert.Equal("world@example.com", words[1].Text);
    }
}
