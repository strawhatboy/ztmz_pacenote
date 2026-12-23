using System.Globalization;
using Xunit;
using ZTMZ.PacenoteTool.Base;

public sealed class PacenoteRecordCultureTests
{
    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    public void ScriptRoundTripPreservesFractionalDistances(string region)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new(region);
            var record = PacenoteRecord.GetFromLine("125.5,#test");
            Assert.Equal(125.5f, record.Distance);
            record.Pacenotes.Add(new Pacenote { Note = "2_left" });
            Assert.Equal("125.5,2_left\t#test", record.ToString());
            Assert.Null(PacenoteRecord.GetFromLine("NaN,").Distance);
            Assert.Null(PacenoteRecord.GetFromLine("1e99,").Distance);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }
}
