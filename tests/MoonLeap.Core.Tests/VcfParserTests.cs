using MoonLeap.Core.Contacts;

namespace MoonLeap.Core.Tests;

public class VcfParserTests
{
    [Fact]
    public void ParsesTypicalAndroidExport()
    {
        const string vcf = "BEGIN:VCARD\r\nVERSION:3.0\r\nFN:Rahul Sharma\r\nN:Sharma;Rahul;;;\r\nTEL;TYPE=HOME:011 2345 6789\r\nTEL;TYPE=CELL:+91 98123-45678\r\nEND:VCARD\r\n" +
                           "BEGIN:VCARD\r\nVERSION:2.1\r\nN:Kumar;Amit;;;\r\nTEL;CELL:98765 43210\r\nEND:VCARD\r\n";
        var c = VcfParser.Parse(vcf, "91");
        Assert.Equal([new VcfContact("Rahul Sharma", "919812345678"), new VcfContact("Amit Kumar", "919876543210")], c);
    }

    [Fact]
    public void DecodesQuotedPrintableAndFoldedLines()
    {
        const string vcf = "BEGIN:VCARD\nVERSION:2.1\nFN;CHARSET=UTF-8;ENCODING=QUOTED-PRINTABLE:=E0=A4=AE=\n=E0=A4=BE=E0=A4=81\nTEL;CELL:+919812345678\nEND:VCARD\n" +
                           "BEGIN:VCARD\nFN:A very long\n  name\nitem1.TEL:+1 (415) 555-0100\nEND:VCARD\n";
        var c = VcfParser.Parse(vcf);
        Assert.Equal("माँ", c[0].Name);
        Assert.Equal("A very long name", c[1].Name);
        Assert.Equal("14155550100", c[1].Number);
    }

    [Theory]
    [InlineData("+91 98123-45678", "91", "919812345678")]
    [InlineData("0091 9812345678", "91", "919812345678")]
    [InlineData("09812345678", "91", "919812345678")]
    [InlineData("9812345678", null, "9812345678")]
    [InlineData("123", "91", null)]
    public void NormalizesNumbers(string raw, string? cc, string? expected) => Assert.Equal(expected, VcfParser.Normalize(raw, cc));
}
