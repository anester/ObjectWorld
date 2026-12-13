namespace ObjectWorld.Core.Tests;

public class AlertCenterTests
{
    private readonly AlertCenter _alerts = new();
    private readonly List<PopupMessage> _popups = [];

    public AlertCenterTests() => _alerts.Popup += _popups.Add;

    [Fact]
    public void ThereIsOnePerKey_UntilItIsCleared()
    {
        Assert.True(_alerts.Raise(AlertSeverity.Warning, "Shop restarted", "once", key: "shop"));
        Assert.False(_alerts.Raise(AlertSeverity.Warning, "Shop restarted", "twice", key: "shop"));
        _alerts.Raise(AlertSeverity.Info, "Mail is slow");

        Assert.Equal(["twice", ""], _alerts.All.Select(a => a.Detail));
        Assert.True(_alerts.Clear("shop"));
        Assert.False(_alerts.Clear("shop"));
        Assert.Equal("Mail is slow", Assert.Single(_alerts.All).Key);
    }

    [Fact]
    public void ANewCriticalAlert_PopsUpOnce_AndSoDoesOneThatBecomesCritical()
    {
        _alerts.Raise(AlertSeverity.Warning, "Shop");
        Assert.Empty(_popups);
        _alerts.Raise(AlertSeverity.Critical, "Shop", "down");
        _alerts.Raise(AlertSeverity.Critical, "Shop", "still down");
        Assert.Equal("down", Assert.Single(_popups).Detail);

        // A rule may ask for a pop-up, or for only the list.
        _alerts.Raise(AlertSeverity.Info, "Deploy done", popup: true);
        _alerts.Raise(AlertSeverity.Critical, "Quiet", popup: false);
        Assert.Equal(2, _popups.Count);
    }

    [Fact]
    public void TheMostSevereComeFirst_AndTheListIsBounded()
    {
        _alerts.Raise(AlertSeverity.Critical, "worst", popup: false);
        for (var i = 0; i < AlertCenter.MaxAlerts + 5; i++)
            _alerts.Raise(AlertSeverity.Info, $"info {i}");

        var all = _alerts.All;
        Assert.Equal(AlertCenter.MaxAlerts, all.Count);
        Assert.Equal(["worst", $"info {AlertCenter.MaxAlerts + 4}"], all.Take(2).Select(a => a.Title));
        Assert.DoesNotContain(all, a => a.Title == "info 0");
    }
}
