using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

namespace Subnetly.Tests;

public class SubnetValidationTests : IDisposable
{
    readonly DirectoryInfo dir = Directory.CreateTempSubdirectory();
    Store Create() => new(Path.Combine(dir.FullName, "subnets.subnetly"), true);
    public void Dispose() => dir.Delete(true);

    [Theory]
    [InlineData("", "CidrMissing")]
    [InlineData("/24", "IpMissing")]
    [InlineData("192.168.300.0/24", "IpInvalid")]
    [InlineData("192.168.1.0", "PrefixMissing")]
    [InlineData("192.168.1.0/", "PrefixMissing")]
    [InlineData("192.168.1.0/33", "PrefixInvalid")]
    [InlineData("192.168.1.0/24/2", "PrefixInvalid")]
    public void CidrErrorsAreSpecific(string input, string key)
    {
        using var db = Create();
        Assert.Equal(key, db.CheckSubnet(0, false, "", input, "", "")["Cidr"].Key);
    }

    [Fact]
    public void NormalizedDuplicatesAndShrinkingAreCheckedInTheCorrectGroup()
    {
        using var db = Create();
        var id = db.Save(new(0, "A", "", new("192.168.0.0/24")));
        db.Save(db.Subnets().Single(), new Entry(Network.Parse("192.168.0.240"), State.Reserved));
        var duplicate = db.CheckSubnet(0, false, "A", "192.168.0.1/24", "", "")["Cidr"];
        Assert.Equal("SubnetDuplicate", duplicate.Key);
        Assert.Contains("192.168.0.0/24", duplicate.Message);
        Assert.Empty(db.CheckSubnet(id, false, "A", "192.168.0.1/24", "", ""));
        Assert.Empty(db.CheckSubnet(0, false, "B", "192.168.0.1/24", "", ""));
        var issue = db.CheckSubnet(id, false, "A", "192.168.0.0/25", "", "")["Cidr"];
        Assert.Equal("SubnetExcludes", issue.Key);
        Assert.Equal(1L, Assert.Single(issue.Arguments));
    }

    [Fact]
    public void GatewayErrorsUseUsableRangeAndAllowPointToPointLinks()
    {
        using var db = Create();
        var issues = db.CheckSubnet(0, false, "", "10.0.0.0/24", "10.0.0.255", "4095");
        Assert.Equal("VlanInvalid", issues["Vlan"].Key);
        Assert.Equal("GatewayOutside", issues["Gateway"].Key);
        Assert.Contains("10.0.0.1", issues["Gateway"].Message);
        Assert.Contains("10.0.0.254", issues["Gateway"].Message);
        Assert.Empty(db.CheckSubnet(0, false, "", "10.0.0.0/31", "10.0.0.0", "1"));
        Assert.Empty(db.CheckSubnet(0, false, "", "10.0.0.1/32", "10.0.0.1", "4094"));
    }

    [AvaloniaFact]
    public void InvalidSaveShowsAllErrorsAndKeepsEditingUntilCorrected()
    {
        using var db = Create();
        var window = new MainWindow(new Workspace(db));
        window.Show();
        try
        {
            void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Click(window.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, Texts.T("Add"))));
            var dialog = window.OwnedWindows.Single();
            IEnumerable<T> Controls<T>() => dialog.GetLogicalDescendants().OfType<T>();
            var groups = Controls<ComboBox>().Single();
            var boxes = Controls<TextBox>().ToArray();
            var save = Controls<Button>().Single(b => Equals(b.Content, Texts.T("Save")));
            bool Visible(string text) => Controls<TextBlock>().Any(b => b.IsEffectivelyVisible && b.Text == text);
            string Required(string key) => string.Format(Texts.T("RequiredLabel"), Texts.T(key));
            Assert.True(Visible(Required("Cidr")));
            Assert.False(Visible(Required("NewGroupName")));
            groups.SelectedIndex = groups.ItemCount - 1;
            Assert.True(Visible(Required("NewGroupName")));
            boxes[3].Text = "bad";
            boxes[4].Text = "abc";
            Click(save);
            foreach (var key in new[] { "GroupMissing", "CidrMissing", "GatewayInvalid", "VlanInvalid" })
                Assert.True(Visible(Texts.T(key)), key);
            Assert.True(boxes[0].IsFocused);
            Assert.Empty(db.Subnets());
            Assert.False(db.CanUndo);
            groups.SelectedIndex = 0;
            boxes[2].Text = "10.0.0.20/24";
            boxes[3].Text = "";
            boxes[4].Text = "";
            Assert.False(Visible(Texts.T("CidrMissing")));
            Click(save);
            Assert.Empty(window.OwnedWindows);
            Assert.Equal("10.0.0.0/24", Assert.Single(db.Subnets()).Net.ToString());
        }
        finally { window.Close(); }
    }
}
