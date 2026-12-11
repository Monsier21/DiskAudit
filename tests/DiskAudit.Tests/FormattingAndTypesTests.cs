using System.Globalization;
using DiskAudit.Analysis;
using DiskAudit.UI;
using Xunit;

namespace DiskAudit.Tests;

public class FormattingAndTypesTests
{
    public FormattingAndTypesTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    }

    [Theory]
    [InlineData(0, "0 Б")]
    [InlineData(1023, "1023 Б")]
    [InlineData(1024, "1.00 КБ")]
    [InlineData(1536, "1.50 КБ")]
    [InlineData(10L * 1024 * 1024, "10.0 МБ")]
    [InlineData(5L * 1024 * 1024 * 1024, "5.00 ГБ")]
    public void Size_FormatsHumanReadable(long bytes, string expected)
    {
        Assert.Equal(expected, Fmt.Size(bytes));
    }

    [Theory]
    [InlineData(".mp4", "Видео")]
    [InlineData(".ISO", "Образы дисков")]
    [InlineData(".zip", "Архивы")]
    [InlineData(".vhdx", "Виртуальные диски")]
    [InlineData("", FileTypes.NoExtension)]
    [InlineData(".qwertyxyz", FileTypes.Other)]
    public void Categorize_MapsExtensions(string ext, string expected)
    {
        Assert.Equal(expected, FileTypes.Categorize(ext));
    }
}
