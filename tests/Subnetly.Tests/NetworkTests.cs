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

public class NetworkTests
{
    [Theory]
    [InlineData("192.168.1.99/24", "192.168.1.1", "192.168.1.254", 254)]
    [InlineData("0.0.0.0/0", "0.0.0.1", "255.255.255.254", 4294967294L)]
    [InlineData("10.0.0.1/31", "10.0.0.0", "10.0.0.1", 2)]
    [InlineData("255.255.255.255/32", "255.255.255.255", "255.255.255.255", 1)]
    public void Range(string cidr, string first, string last, long count)
    {
        var n = new Network(cidr);
        Assert.Equal(first, Network.Ip(n.First));
        Assert.Equal(last, Network.Ip(n.Last));
        Assert.Equal(count, n.Usable);
        Assert.Equal(uint.MaxValue, n.Mask + n.Total - 1);
    }

    [Theory]
    [InlineData("1.2.3/24")]
    [InlineData("1.2.3.4/33")]
    [InlineData("256.2.3.4/16")]
    public void Invalid(string value) => Assert.Throws<FormatException>(() => new Network(value));
}
