using ObjectWorld.Extensions.Spreadsheet;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

public class NumberFormatTests
{
    private static string Show(double n, string? format) => NumberFormat.Format(CellValue.Of(n), format).Text;

    [Theory]
    [InlineData(1234.567, null, "1234.567")]
    [InlineData(1234.567, "General", "1234.567")]
    [InlineData(1234.567, "0", "1235")]
    [InlineData(1234.567, "0.00", "1234.57")]
    [InlineData(1234.567, "#,##0", "1,235")]
    [InlineData(1234567.891, "#,##0.00", "1,234,567.89")]
    [InlineData(0.5, "0.00", "0.50")]
    [InlineData(0.5, "#.00", ".50")]
    [InlineData(0.256, "0%", "26%")]
    [InlineData(0.256, "0.0%", "25.6%")]
    [InlineData(5, "$#,##0.00", "$5.00")]
    [InlineData(-5, "$#,##0.00", "-$5.00")]
    [InlineData(12, "000", "012")]
    [InlineData(1.5, "0.#", "1.5")]
    [InlineData(2, "0.#", "2")]
    [InlineData(1234.5, "0.00E+00", "1.23E+03")]
    [InlineData(0.00012, "0.00E+00", "1.20E-04")]
    [InlineData(5, "0 \"units\"", "5 units")]
    [InlineData(1500000, "0.0,,\"M\"", "1.5M")]
    public void Numbers_are_shown_by_their_format(double value, string? format, string expected) =>
        Assert.Equal(expected, Show(value, format));

    [Fact]
    public void Sections_choose_by_sign_and_ask_for_colours()
    {
        const string format = "$#,##0.00;[Red]($#,##0.00);\"zero\"";
        Assert.Equal(new FormattedValue("$5.00", null), NumberFormat.Format(CellValue.Of(5), format));
        Assert.Equal(new FormattedValue("($5.00)", "Red"), NumberFormat.Format(CellValue.Of(-5), format));
        Assert.Equal(new FormattedValue("zero", null), NumberFormat.Format(CellValue.Of(0), format));
        Assert.Equal("-5", Show(-5, "0"));
    }

    [Theory]
    [InlineData(46085, "m/d/yyyy", "3/4/2026")]
    [InlineData(46085, "yyyy-mm-dd", "2026-03-04")]
    [InlineData(46085, "dd mmm yyyy", "04 Mar 2026")]
    [InlineData(46085, "dddd, mmmm d", "Wednesday, March 4")]
    [InlineData(46085.75, "h:mm AM/PM", "6:00 PM")]
    [InlineData(46085.75, "hh:mm:ss", "18:00:00")]
    [InlineData(46085.5, "m/d/yyyy h:mm", "3/4/2026 12:00")]
    [InlineData(46085.0104167, "h:mm:ss", "0:15:00")]
    [InlineData(46085, "yy/m/d", "26/3/4")]
    public void Dates_and_times_use_the_serial_day_count(double serial, string format, string expected) =>
        Assert.Equal(expected, Show(serial, format));

    [Fact]
    public void Other_kinds_pass_through_and_dates_out_of_range_say_so()
    {
        Assert.Equal("abc", NumberFormat.Format(CellValue.Of("abc"), "0.00").Text);
        Assert.Equal("TRUE", NumberFormat.Format(CellValue.Of(true), "0.00").Text);
        Assert.Equal("", NumberFormat.Format(CellValue.Empty, "0.00").Text);
        Assert.Equal("#NUM!", Show(-5, "m/d/yyyy;m/d/yyyy"));
        Assert.Equal("0.1", Show(0.1, "@"));
        Assert.True(NumberFormat.IsDate("m/d/yyyy"));
        Assert.False(NumberFormat.IsDate("0.00E+00"));
        Assert.False(NumberFormat.IsDate("0.00"));
        Assert.False(NumberFormat.IsDate(null));
    }
}
