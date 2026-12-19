using D365TestCenter.Cli;
using D365TestCenter.Cli.UiAutomation;
using Xunit;

namespace D365TestCenter.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ConsoleOutputCollection
{
    public const string Name = "Console output";
}

[Collection(ConsoleOutputCollection.Name)]
public sealed class UiStorageStateSetupTests
{
    [Theory]
    [InlineData("TEST")]
    [InlineData("UAT")]
    public void NonDevNotice_NamesEnvironmentAndKeepsScope(string umgebung)
    {
        var notice = string.Join(
            Environment.NewLine,
            StorageStateSetup.GetWriteEnabledEnvironmentNotice(umgebung));

        Assert.Contains(umgebung, notice);
        Assert.Contains("regelt das Projekt", notice);
        Assert.Contains("erweitert den beauftragten Testumfang nicht", notice);
    }

    // Hard guard: "-dev." and "-test." are always accepted; further environments
    // only when the caller names them via --allow-env.
    [Theory]
    [InlineData("https://contoso-dev.crm4.dynamics.com", "DEV")]
    [InlineData("https://contoso-test.crm4.dynamics.com", "TEST")]
    public void TryResolveEnvironment_AcceptsDevAndTest(string org, string erwartet)
    {
        Assert.True(StorageStateSetup.TryResolveEnvironment(org, null, out var umgebung));
        Assert.Equal(erwartet, umgebung);
    }

    [Theory]
    [InlineData("https://contoso-uat.crm4.dynamics.com", "uat", "UAT")]
    [InlineData("https://contoso-sandbox2.crm4.dynamics.com", " Sandbox2 ", "SANDBOX2")]
    [InlineData("https://contoso-dev.crm4.dynamics.com", "uat", "DEV")]
    public void TryResolveEnvironment_AcceptsExplicitlyAllowedEnvironment(string org, string allow, string erwartet)
    {
        Assert.True(StorageStateSetup.TryResolveEnvironment(org, [allow], out var umgebung));
        Assert.Equal(erwartet, umgebung);
    }

    [Theory]
    [InlineData("https://contoso-prod.crm4.dynamics.com")]
    [InlineData("https://contoso-perftest.crm4.dynamics.com")]
    [InlineData("https://contoso-uat.crm4.dynamics.com")]
    [InlineData("https://contoso.crm4.dynamics.com")]
    [InlineData("https://contoso-prod.crm4.dynamics.com/main.aspx?x=-test.")]
    [InlineData("https://contoso-prod.crm4.dynamics.com/-test./main.aspx")]
    [InlineData("contoso-test.crm4.dynamics.com")]
    [InlineData("")]
    public void TryResolveEnvironment_RefusesEverythingElse(string org)
    {
        Assert.False(StorageStateSetup.TryResolveEnvironment(org, null, out var umgebung));
        Assert.Equal(string.Empty, umgebung);
    }

    [Theory]
    [InlineData("https://contoso-prod.crm4.dynamics.com", "")]
    [InlineData("https://contoso-prod.crm4.dynamics.com", "-prod.")]
    [InlineData("https://contoso-prod.crm4.dynamics.com", "uat")]
    [InlineData("https://contoso-prod.crm4.dynamics.com", "prod")]
    [InlineData("https://contoso-prd.crm4.dynamics.com", "PRD")]
    public void TryResolveEnvironment_IgnoresEmptyOrMalformedMarkers(string org, string allow)
    {
        Assert.False(StorageStateSetup.TryResolveEnvironment(org, [allow], out _));
    }

    // --allow-host: exactly one full host per call, for orgs without a marker.
    [Theory]
    [InlineData("https://org37d765dc.crm17.dynamics.com", "org37d765dc.crm17.dynamics.com")]
    [InlineData("https://ORG37D765DC.crm17.dynamics.com/main.aspx", " org37d765dc.CRM17.dynamics.com ")]
    public void TryResolveEnvironment_AcceptsExactlyTheAllowedHost(string org, string allowHost)
    {
        Assert.True(StorageStateSetup.TryResolveEnvironment(org, null, out var umgebung, allowHost));
        Assert.Equal("org37d765dc.crm17.dynamics.com", umgebung);
    }

    [Theory]
    [InlineData("https://org37d765dc.crm17.dynamics.com", null)]
    [InlineData("https://org37d765dc.crm17.dynamics.com", "")]
    [InlineData("https://org37d765dc.crm17.dynamics.com", "org11111111.crm17.dynamics.com")]
    [InlineData("https://org37d765dc.crm17.dynamics.com", "crm17.dynamics.com")]
    [InlineData("https://org37d765dc.crm17.dynamics.com", "*.crm17.dynamics.com")]
    [InlineData("https://org37d765dc.crm17.dynamics.com", "https://org37d765dc.crm17.dynamics.com")]
    [InlineData("http://org37d765dc.crm17.dynamics.com", "org37d765dc.crm17.dynamics.com")]
    [InlineData("https://org37d765dc.example.com", "org37d765dc.example.com")]
    [InlineData("https://contoso-prod.crm4.dynamics.com", "contoso-prod.crm4.dynamics.com")]
    [InlineData("https://contoso.crm4.dynamics.com", "contoso.crm4.dynamics.com.evil")]
    [InlineData("https://live.crm4.dynamics.com", "live.crm4.dynamics.com")]
    [InlineData("https://contoso-prd-eu.crm4.dynamics.com", "contoso-prd-eu.crm4.dynamics.com")]
    [InlineData("https://production.crm4.dynamics.com", "production.crm4.dynamics.com")]
    public void TryResolveEnvironment_AllowHost_RefusesEverythingElse(string org, string? allowHost)
    {
        Assert.False(StorageStateSetup.TryResolveEnvironment(org, null, out var umgebung, allowHost));
        Assert.Equal(string.Empty, umgebung);
    }

    [Fact]
    public void TryResolveEnvironment_AllowHost_DoesNotChangeMarkerRules()
    {
        Assert.True(StorageStateSetup.TryResolveEnvironment("https://contoso-dev.crm4.dynamics.com", null, out var dev,
            "org37d765dc.crm17.dynamics.com"));
        Assert.Equal("DEV", dev);
        Assert.False(StorageStateSetup.TryResolveEnvironment("https://contoso.crm4.dynamics.com", ["uat"], out _,
            "org37d765dc.crm17.dynamics.com"));
    }

    // --browser-channel: bundled Chromium by default, an installed browser on request.
    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData("msedge", "msedge")]
    [InlineData(" MSEdge ", "msedge")]
    [InlineData("chrome", "chrome")]
    public void BrowserChannel_NormalizesKnownChannels(string? value, string? expected)
    {
        Assert.True(BrowserChannel.TryNormalize(value, out var channel, out var error));
        Assert.Equal(expected, channel);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("edge")]
    [InlineData("firefox")]
    [InlineData("msedge;calc")]
    public void BrowserChannel_RefusesUnknownChannels(string value)
    {
        Assert.False(BrowserChannel.TryNormalize(value, out var channel, out var error));
        Assert.Null(channel);
        Assert.Contains("msedge", error);
    }

    [Fact]
    public async Task Run_BindsAllOptions_AndRefusesUnknownChannelBeforeConnecting()
    {
        var (exitCode, text) = await InvokeCli(["run", "--org", "https://contoso-dev.crm4.dynamics.com",
            "--filter", "ABC-UI-*", "--config", "standard", "--browser-channel", "edgy"]);

        Assert.Equal(2, exitCode);
        Assert.Contains("Org:    https://contoso-dev.crm4.dynamics.com", text);
        Assert.Contains("Filter: ABC-UI-*", text);
        Assert.Contains("--browser-channel 'edgy' ist unbekannt", text);
        Assert.DoesNotContain("Verbunden", text);
    }

    [Fact]
    public async Task UiSetup_RefusesUnknownChannel_BeforeBrowserStart()
    {
        var (exitCode, text) = await InvokeCli(["ui-setup", "--org", "https://contoso-dev.crm4.dynamics.com",
            "--browser-channel", "edgy"]);

        Assert.Equal(1, exitCode);
        Assert.Contains("--browser-channel 'edgy' ist unbekannt", text);
        Assert.DoesNotContain("Storage-State-Setup", text);
    }

    [Fact]
    public async Task Help_ListsBrowserChannel_ForRunAndUiSetup()
    {
        var (_, run) = await InvokeCli(["run", "--help"]);
        var (_, setup) = await InvokeCli(["ui-setup", "--help"]);
        Assert.Contains("--browser-channel", run);
        Assert.Contains("--browser-channel", setup);
    }

    private static async Task<(int ExitCode, string Text)> InvokeCli(string[] args)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        using var output = new StringWriter();
        using var error = new StringWriter();
        try
        {
            Console.SetOut(output);
            Console.SetError(error);
            var exitCode = await Program.Main(args);
            return (exitCode, output.ToString() + error.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    [Fact]
    public async Task UiSetupHelp_ListsAllowEnvOption()
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        using var output = new StringWriter();
        using var error = new StringWriter();

        try
        {
            Console.SetOut(output);
            Console.SetError(error);

            var exitCode = await Program.Main(["ui-setup", "--help"]);

            Assert.Equal(0, exitCode);
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }

        var help = output.ToString() + error.ToString();
        Assert.Contains("--allow-env", help);
        Assert.Contains("--allow-host", help);
        Assert.DoesNotContain("DEV-only", help);
    }
}
