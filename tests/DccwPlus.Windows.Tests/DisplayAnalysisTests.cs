using DccwPlus.Windows;
using Xunit;

namespace DccwPlus.Windows.Tests;

public sealed class DisplayAnalysisTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"MONITOR\GSM5BB8\{4d36e96e-e325-11ce-bfc1-08002be10318}\0001")]
    [InlineData(@"\\?\DISPLAY#bad segment#x")]
    [InlineData(@"\\?\DISPLAY#GSM5BB8")]
    public void OnlyDisplayDevicePathsReachTheRegistry(string? path) => Assert.Empty(WindowsMonitorIdentity.ReadEdid(path));

    [Fact]
    public void ADevicePathWithoutEdidStillIdentifiesTheMonitor()
    {
        var identity = WindowsMonitorIdentity.Read(@"MONITOR\GSM5BB8\{4d36e96e-e325-11ce-bfc1-08002be10318}\0001");
        Assert.NotNull(identity);
        Assert.Equal("device-path", identity!.Kind);
        Assert.Null(WindowsMonitorIdentity.Read(" "));
    }
}
