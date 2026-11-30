using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ClaudeCodexBattery;

public static class ParserTests
{
    private static int failures;

    [STAThread]
    public static int Main()
    {
        TrayApplicationContext parser = new TrayApplicationContext(true);

        AssertFalse(parser.ParseClaudeJson("{}", ConnectionState.Connected, "test"), "Claude rejects missing windows");
        AssertTrue(parser.ParseClaudeJson(
            "{\"five_hour\":{\"utilization\":23.4,\"resets_at\":\"2099-01-01T00:00:00Z\"}," +
            "\"seven_day\":{\"utilization\":70,\"resets_at\":\"2099-01-02T00:00:00Z\"}}",
            ConnectionState.Connected, "test"), "Claude parses valid response");
        AssertEqual(77, TrayApplicationContext.Claude5h.PercentLeft, "Claude 5h remaining");
        AssertEqual(30, TrayApplicationContext.ClaudeWk.PercentLeft, "Claude weekly remaining");

        AssertFalse(parser.ParseCodexLiveJson("{}", ConnectionState.Connected, "test"), "Codex rejects missing rate_limit");
        AssertTrue(parser.ParseCodexLiveJson(
            "{\"rate_limit\":{\"primary_window\":{\"used_percent\":12,\"limit_window_seconds\":18000,\"reset_at\":4102444800}," +
            "\"secondary_window\":{\"used_percent\":34,\"limit_window_seconds\":604800,\"reset_at\":4102444800}}}",
            ConnectionState.Connected, "test"), "Codex parses valid response");
        AssertEqual(88, TrayApplicationContext.Codex5h.PercentLeft, "Codex 5h remaining");
        AssertEqual(66, TrayApplicationContext.CodexWk.PercentLeft, "Codex weekly remaining");

        ResetUsage();
        AssertTrue(parser.ParseClaudeJson(
            "{\"seven_day\":{\"utilization\":100,\"resets_at\":\"2099-01-02T00:00:00Z\"}}",
            ConnectionState.OfflineCached, "test"), "Claude accepts a weekly-only response");
        AssertEqual(-1, TrayApplicationContext.Claude5h.PercentLeft, "Claude missing 5h stays unavailable");
        AssertEqual(0, TrayApplicationContext.ClaudeWk.PercentLeft, "Claude 100% used clamps to zero remaining");

        ResetUsage();
        AssertTrue(parser.ParseCodexLiveJson(
            "{\"rate_limit\":{\"primary_window\":{\"used_percent\":44.6,\"limit_window_seconds\":604800,\"reset_at\":4102444800}," +
            "\"secondary_window\":{\"used_percent\":5,\"limit_window_seconds\":18000,\"reset_at\":4102444800}}}",
            ConnectionState.Connected, "test"), "Codex classifies reversed API window order by duration");
        AssertEqual(95, TrayApplicationContext.Codex5h.PercentLeft, "Codex reversed 5h remaining");
        AssertEqual(55, TrayApplicationContext.CodexWk.PercentLeft, "Codex decimal weekly remaining");

        ResetUsage();
        AssertFalse(parser.ParseCodexLiveJson(
            "{\"rate_limit\":{\"primary_window\":{\"limit_window_seconds\":18000}}}",
            ConnectionState.Connected, "test"), "Codex rejects windows without percentages");
        AssertEqual(-1, TrayApplicationContext.Codex5h.PercentLeft, "Codex never invents a missing percentage");

        ResetUsage();
        AssertTrue(parser.ParseClaudeJson(
            "{\"five_hour\":{\"utilization\":-5,\"extra\":{\"future\":true}}," +
            "\"seven_day\":{\"utilization\":150}}",
            ConnectionState.Connected, "test"), "Claude ignores unknown fields and accepts numeric boundaries");
        AssertEqual(100, TrayApplicationContext.Claude5h.PercentLeft, "Claude negative usage clamps to 100 remaining");
        AssertEqual(0, TrayApplicationContext.ClaudeWk.PercentLeft, "Claude over-100 usage clamps to zero remaining");
        AssertEqual("unknown", TrayApplicationContext.Claude5h.ResetTimeStr, "Claude missing reset is explicit");

        ResetUsage();
        AssertTrue(parser.ParseClaudeJson(
            "{\"five_hour\":{\"utilization\":10},\"limits\":[" +
            "{\"kind\":\"weekly_scoped\",\"percent\":91,\"resets_at\":\"2099-01-02T00:00:00Z\"," +
            "\"scope\":{\"model\":{\"display_name\":\"Fable\"}}}]}",
            ConnectionState.Connected, "test"), "Claude parses a model-scoped weekly limit");
        AssertEqual(9, TrayApplicationContext.ModelWk.PercentLeft, "Model cap weekly remaining");
        AssertEqual("Fable Week", TrayApplicationContext.ModelWk.Name, "Model cap is named by the API");
        AssertEqual("CF", TrayApplicationContext.ModelWk.WindowLabel, "Model cap label follows the model name");

        // A new top model must not make the row disappear: the parser used to
        // match the literal name "Fable" and dropped everything else.
        ResetUsage();
        AssertTrue(parser.ParseClaudeJson(
            "{\"five_hour\":{\"utilization\":10},\"limits\":[" +
            "{\"kind\":\"weekly_scoped\",\"percent\":50,\"resets_at\":\"2099-01-02T00:00:00Z\"," +
            "\"scope\":{\"model\":{\"display_name\":\"Opus 5\"}}}]}",
            ConnectionState.Connected, "test"), "Claude parses a renamed top model");
        AssertEqual(50, TrayApplicationContext.ModelWk.PercentLeft, "Renamed model still reports remaining");
        AssertEqual("Opus 5 Week", TrayApplicationContext.ModelWk.Name, "Renamed model relabels the row");
        AssertEqual("CO", TrayApplicationContext.ModelWk.WindowLabel, "Renamed model relabels the capsule");

        ResetUsage();
        AssertTrue(parser.ParseClaudeJson(
            "{\"five_hour\":{\"utilization\":10},\"limits\":[" +
            "{\"kind\":\"weekly\",\"percent\":50}]}",
            ConnectionState.Connected, "test"), "Claude tolerates limits with no model scope");
        AssertEqual(-1, TrayApplicationContext.ModelWk.PercentLeft, "Model row stays hidden without a scoped limit");

        AssertEqual("CF", TrayApplicationContext.ModelCapLabel("Fable"), "Label derives from the first letter");
        AssertEqual("CO", TrayApplicationContext.ModelCapLabel("Opus 4.8"), "Label ignores version digits");
        AssertEqual("CM", TrayApplicationContext.ModelCapLabel(""), "Empty model name falls back");

        ResetUsage();
        AssertTrue(parser.ParseCodexLiveJson(
            "{\"unknown_top_level\":true,\"rate_limit\":{\"primary_window\":{\"used_percent\":\"25\",\"limit_window_seconds\":18000,\"reset_at\":1}}}",
            ConnectionState.Connected, "test"), "Codex tolerates unknown fields and numeric strings");
        AssertEqual(75, TrayApplicationContext.Codex5h.PercentLeft, "Codex numeric string percentage");
        AssertEqual("now", TrayApplicationContext.Codex5h.ResetTimeStr, "Expired reset is explicit");

        // The API answers 200 with "five_hour": null while no 5h window is open. That is a
        // valid answer (live -> nothing spent -> 100% left), and the unknown case is never
        // filled in with a made-up number.
        ResetUsage();
        AssertTrue(parser.ParseClaudeJson(
            "{\"five_hour\":null,\"seven_day\":{\"utilization\":40,\"resets_at\":\"2099-01-02T00:00:00Z\"}}",
            ConnectionState.Connected, "test"), "Claude accepts a live five_hour null");
        AssertEqual(100, TrayApplicationContext.Claude5h.PercentLeft, "Live five_hour null reads as full");
        AssertEqual("no 5h window open", TrayApplicationContext.Claude5h.ResetTimeStr, "Live five_hour null says no window is open");
        AssertTrue(TrayApplicationContext.Claude5h.State == ConnectionState.Connected, "Live five_hour null counts as connected");
        AssertEqual(60, TrayApplicationContext.ClaudeWk.PercentLeft, "Weekly still parses next to five_hour null");

        ResetUsage();
        AssertTrue(parser.ParseClaudeJson(
            "{\"five_hour\":null,\"seven_day\":{\"utilization\":40,\"resets_at\":\"2099-01-02T00:00:00Z\"}}",
            ConnectionState.OfflineCached, "test"), "Claude accepts a cached five_hour null");
        AssertEqual(-1, TrayApplicationContext.Claude5h.PercentLeft, "Cached five_hour null stays unknown, not full");
        AssertEqual("unknown until the usage API answers", TrayApplicationContext.Claude5h.ResetTimeStr, "Cached five_hour null explains the unknown");
        AssertTrue(TrayApplicationContext.Claude5h.State == ConnectionState.OfflineCached, "Cached five_hour null keeps the row visible");

        ResetUsage();
        AssertTrue(parser.ParseClaudeJson(
            "{\"five_hour\":null}", ConnectionState.Connected, "test"), "Claude accepts five_hour null as the only field");
        AssertFalse(parser.ParseClaudeJson("{\"seven_day\":null}", ConnectionState.Connected, "test"), "Claude rejects a body without the five_hour key and no data");

        // A cached window whose reset has passed has refilled; a future reset keeps its number
        ResetUsage();
        AssertTrue(parser.ParseClaudeJson(
            "{\"five_hour\":{\"utilization\":80,\"resets_at\":\"2000-01-01T00:00:00Z\"}," +
            "\"seven_day\":{\"utilization\":40,\"resets_at\":\"2099-01-02T00:00:00Z\"}}",
            ConnectionState.OfflineCached, "test"), "Claude parses a cached window past its reset");
        AssertEqual(100, TrayApplicationContext.Claude5h.PercentLeft, "Expired cached 5h window reads as 0% used");
        AssertEqual(60, TrayApplicationContext.ClaudeWk.PercentLeft, "Unexpired weekly window keeps its usage");

        // Ask-at-most-every-5-minutes and the failure pause
        DateTime t0 = new DateTime(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc);
        AssertTrue(TrayApplicationContext.IsUsageCacheFresh(t0.AddSeconds(-299), t0), "Cache 299s old is served as live");
        AssertFalse(TrayApplicationContext.IsUsageCacheFresh(t0.AddSeconds(-300), t0), "Cache 300s old is asked again");
        AssertFalse(TrayApplicationContext.IsUsageCacheFresh(t0.AddSeconds(60), t0), "Cache from the future is not trusted");
        AssertEqual(300, TrayApplicationContext.NextUsagePauseSeconds(0), "First pause is 5 minutes");
        AssertEqual(600, TrayApplicationContext.NextUsagePauseSeconds(300), "Pause doubles");
        AssertEqual(1200, TrayApplicationContext.NextUsagePauseSeconds(600), "Pause doubles again");
        AssertEqual(1800, TrayApplicationContext.NextUsagePauseSeconds(1200), "Pause caps at 30 minutes");
        AssertEqual(1800, TrayApplicationContext.NextUsagePauseSeconds(1800), "Pause stays at the cap");
        AssertEqual(300, TrayApplicationContext.UsagePauseSecondsFor(300, 120), "Smaller Retry-After keeps the pause");
        AssertEqual(900, TrayApplicationContext.UsagePauseSecondsFor(300, 900), "Larger Retry-After wins");
        AssertEqual(1800, TrayApplicationContext.UsagePauseSecondsFor(300, 99999), "Retry-After is capped at 30 minutes");
        System.Collections.Generic.Dictionary<string, object> withNull = new System.Collections.Generic.Dictionary<string, object>();
        withNull["five_hour"] = null;
        AssertTrue(TrayApplicationContext.HasFiveHourKey(withNull), "A null five_hour value still counts as the key being present");
        AssertFalse(TrayApplicationContext.HasFiveHourKey(new System.Collections.Generic.Dictionary<string, object>()), "No key is not an answer");

        AssertThrows(delegate
        {
            parser.ParseClaudeJson("{truncated", ConnectionState.Connected, "test");
        }, "Malformed Claude JSON is rejected by the parser");
        AssertThrows(delegate
        {
            parser.ParseCodexLiveJson("<html>error</html>", ConnectionState.Connected, "test");
        }, "HTML Codex error body is rejected by the parser");

        AssertTrue(parser.TryBeginRefresh(), "First refresh enters the gate");
        for (int i = 0; i < 20; i++)
        {
            AssertFalse(parser.TryBeginRefresh(), "Concurrent refresh is rejected " + i);
        }
        parser.EndRefresh();
        AssertTrue(parser.TryBeginRefresh(), "Refresh gate reopens after completion");
        parser.EndRefresh();

        string cacheDirectory = Path.Combine(Path.GetTempPath(), "ClaudeCodexBatteryTests-" + Guid.NewGuid().ToString("N"));
        string cacheFile = Path.Combine(cacheDirectory, "usage.json");
        try
        {
            TrayApplicationContext.WriteCacheAtomic(cacheFile, "one");
            TrayApplicationContext.WriteCacheAtomic(cacheFile, "two");
            AssertEqual("two", File.ReadAllText(cacheFile), "Atomic cache replaces existing content");
            AssertEqual(0, Directory.GetFiles(cacheDirectory, "*.tmp.*").Length, "Atomic cache leaves no temp files");
        }
        finally
        {
            if (Directory.Exists(cacheDirectory)) Directory.Delete(cacheDirectory, true);
        }

        MetricVisibilitySettings defaultVisibility = MetricVisibilitySettings.Parse(new string[0]);
        AssertTrue(defaultVisibility.Get("claude5h"), "Visibility defaults Claude 5h to shown");
        AssertTrue(defaultVisibility.Get("codexWeek"), "Visibility defaults Codex Week to shown");

        MetricVisibilitySettings visibility = MetricVisibilitySettings.Parse(new string[]
        {
            "pinOpen=True",
            "claude5h=False",
            "fableWeek=False",
            "codexWeek=not-a-bool",
            "futureSetting=False"
        });
        AssertFalse(visibility.Get("claude5h"), "Visibility parses hidden Claude 5h");
        AssertFalse(visibility.Get("fableWeek"), "Visibility parses hidden model week");
        AssertTrue(visibility.Get("codexWeek"), "Invalid visibility value preserves the default");

        visibility.Set("codex5h", false);
        MetricVisibilitySettings visibilityRoundTrip = MetricVisibilitySettings.Parse(visibility.ToLines());
        AssertFalse(visibilityRoundTrip.Get("claude5h"), "Visibility round trip preserves Claude 5h");
        AssertFalse(visibilityRoundTrip.Get("fableWeek"), "Visibility round trip preserves model week");
        AssertFalse(visibilityRoundTrip.Get("codex5h"), "Visibility round trip preserves Codex 5h");
        AssertTrue(visibilityRoundTrip.Get("claudeWeek"), "Visibility round trip preserves shown rows");

        RunVisibleRowsTests();
        RunRenamedModelVisibilityTest();

        if (failures == 0) Console.WriteLine("Parser, refresh gate, cache, settings, and dashboard tests passed.");
        return failures == 0 ? 0 : 1;
    }

    private static void ResetUsage()
    {
        TrayApplicationContext.Claude5h = new BatteryData { Name = "Claude 5h", WindowLabel = "C5" };
        TrayApplicationContext.ClaudeWk = new BatteryData { Name = "Claude Week", WindowLabel = "CW" };
        TrayApplicationContext.ModelWk = new BatteryData { Name = "Model Week", WindowLabel = "CM" };
        TrayApplicationContext.Codex5h = new BatteryData { Name = "Codex 5h", WindowLabel = "X5" };
        TrayApplicationContext.CodexWk = new BatteryData { Name = "Codex Week", WindowLabel = "XW" };
    }

    private static void RunVisibleRowsTests()
    {
        AssertDashboard("Disconnected, all rows shown", false, false,
            Visibility(true, true, true, true, true), "⚡ Usage Limits", "● Claude: Offline | Codex: Offline", 0);
        AssertDashboard("Both connected, all rows hidden", true, true,
            Visibility(false, false, false, false, false), "⚡ Claude · Codex", "● Live Claude | Live Codex", 0);
        AssertDashboard("Both connected, some rows hidden", true, true,
            Visibility(false, true, false, true, false), "⚡ Claude · Codex", "● Live Claude | Live Codex", 2);
        AssertDashboard("Claude only, all rows shown", true, false,
            Visibility(true, true, true, true, true), "⚡ Claude Limits", "● Status: Live Claude", 3);
        AssertDashboard("Codex only, all rows shown", false, true,
            Visibility(true, true, true, true, true), "⚡ Codex Limits", "● Status: Live Codex", 2);
        AssertDashboard("Both connected, all rows shown", true, true,
            Visibility(true, true, true, true, true), "⚡ Claude · Codex", "● Live Claude | Live Codex", 5);
        AssertDashboard("Claude only, all rows hidden", true, false,
            Visibility(false, false, false, false, false), "⚡ Claude Limits", "● Status: Live Claude", 0);
        AssertDashboard("Codex only, all rows hidden", false, true,
            Visibility(false, false, false, false, false), "⚡ Codex Limits", "● Status: Live Codex", 0);
    }

    private static void AssertDashboard(string name, bool claudeConnected, bool codexConnected,
        MetricVisibilitySettings visibility, string expectedHeader, string expectedStatus, int expectedVisibleRows)
    {
        ResetUsage();
        if (claudeConnected)
        {
            ConnectUsage(TrayApplicationContext.Claude5h, "Live Claude");
            ConnectUsage(TrayApplicationContext.ClaudeWk, "Live Claude");
            ConnectUsage(TrayApplicationContext.ModelWk, "Live Claude");
        }
        if (codexConnected)
        {
            ConnectUsage(TrayApplicationContext.Codex5h, "Live Codex");
            ConnectUsage(TrayApplicationContext.CodexWk, "Live Codex");
        }

        using (FlyoutForm form = new FlyoutForm(new TrayApplicationContext(true)))
        {
            GetFlyoutField("metricVisibility").SetValue(form, visibility);
            form.UpdateUI();

            string header = ((Label)GetFlyoutField("lblHeader").GetValue(form)).Text;
            string status = ((Label)GetFlyoutField("lblStatus").GetValue(form)).Text;
            int visibleRows = CountVisibleRows(form);
            AssertEqual(expectedHeader, header, name + " header");
            AssertEqual(expectedStatus, status, name + " status");
            AssertEqual(expectedVisibleRows, visibleRows, name + " visible rows");
            Console.WriteLine("Dashboard: {0} | header={1} | status={2} | visibleRows={3}",
                name, header, status, visibleRows);
        }
    }

    private static int CountVisibleRows(FlyoutForm form)
    {
        const int ControlStateVisible = 0x2;
        int visibleRows = 0;
        MethodInfo getState = typeof(Control).GetMethod("GetState", BindingFlags.NonPublic | BindingFlags.Instance);
        foreach (string panelName in new string[]
        {
            "pnlClaude5h", "pnlClaudeWk", "pnlModelWk", "pnlCodex5h", "pnlCodexWk"
        })
        {
            Panel panel = (Panel)GetFlyoutField(panelName).GetValue(form);
            if ((bool)getState.Invoke(panel, new object[] { ControlStateVisible })) visibleRows++;
        }
        return visibleRows;
    }

    private static FieldInfo GetFlyoutField(string name)
    {
        return typeof(FlyoutForm).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
    }

    private static MetricVisibilitySettings Visibility(bool claude5h, bool claudeWeek, bool fableWeek,
        bool codex5h, bool codexWeek)
    {
        MetricVisibilitySettings visibility = new MetricVisibilitySettings();
        visibility.Set("claude5h", claude5h);
        visibility.Set("claudeWeek", claudeWeek);
        visibility.Set("fableWeek", fableWeek);
        visibility.Set("codex5h", codex5h);
        visibility.Set("codexWeek", codexWeek);
        return visibility;
    }

    private static void ConnectUsage(BatteryData usage, string source)
    {
        usage.State = ConnectionState.Connected;
        usage.PercentLeft = 75;
        usage.ResetTimeStr = "1h";
        usage.SourceInfo = source;
    }

    private static void RunRenamedModelVisibilityTest()
    {
        ResetUsage();
        TrayApplicationContext.ModelWk.Name = "Opus 5 Week";
        ConnectUsage(TrayApplicationContext.ModelWk, "Cached Claude model");
        TrayApplicationContext.ModelWk.State = ConnectionState.OfflineCached;

        using (FlyoutForm form = new FlyoutForm(new TrayApplicationContext(true)))
        {
            MetricVisibilitySettings visibility = Visibility(false, false, true, false, false);
            GetFlyoutField("metricVisibility").SetValue(form, visibility);
            form.UpdateUI();
            Panel panel = (Panel)GetFlyoutField("pnlModelWk").GetValue(form);
            AssertEqual("Opus 5 Week", ((Label)panel.Controls[0]).Text, "Model row keeps its API-derived name");
            AssertEqual(1, CountVisibleRows(form), "Only the renamed model row is shown");

            visibility.ModelWeek = false;
            form.UpdateUI();
            AssertEqual(0, CountVisibleRows(form), "Renamed model row can be hidden");
            AssertEqual("⚡ Claude Limits", ((Label)GetFlyoutField("lblHeader").GetValue(form)).Text,
                "Hidden model row still identifies its provider");
            AssertEqual("● Status: Cached Claude model", ((Label)GetFlyoutField("lblStatus").GetValue(form)).Text,
                "Hidden model row retains its cached source");

            visibility.ModelWeek = true;
            form.UpdateUI();
            AssertEqual(1, CountVisibleRows(form), "Renamed model row can be shown again");
        }
    }

    private static void AssertTrue(bool value, string name)
    {
        if (!value) Fail(name);
    }

    private static void AssertFalse(bool value, string name)
    {
        if (value) Fail(name);
    }

    private static void AssertEqual(int expected, int actual, string name)
    {
        if (expected != actual) Fail(name + ": expected " + expected + ", got " + actual);
    }

    private static void AssertEqual(string expected, string actual, string name)
    {
        if (expected != actual) Fail(name + ": expected " + expected + ", got " + actual);
    }

    private static void AssertThrows(Action action, string name)
    {
        try
        {
            action();
            Fail(name + ": expected an exception");
        }
        catch { }
    }

    private static void Fail(string message)
    {
        failures++;
        Console.Error.WriteLine("FAIL: " + message);
    }
}
