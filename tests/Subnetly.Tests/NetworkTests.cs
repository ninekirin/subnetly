namespace Subnetly.Tests;

public class ResourceTests
{
    [Fact]
    public void SwitchLanguages()
    {
        try
        {
            foreach (var lang in Texts.Languages)
            {
                Texts.Language = lang;
                Assert.NotEmpty(Texts.T("Add"));
            }
            Texts.Language = "fr";
            Assert.Equal("Add subnet", Texts.T("Add"));
        }
        finally { Texts.Language = ""; }
    }
}
