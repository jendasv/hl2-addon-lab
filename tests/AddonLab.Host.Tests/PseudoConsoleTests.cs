using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using AddonLab.Host.Terminal;
using AddonLab.Host.Ui;
using FluentAssertions;

namespace AddonLab.Host.Tests;

public sealed class PseudoConsoleTests
{
    private static ProcessStartInfo Cmd(params string[] args)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe")) { WorkingDirectory = Path.GetTempPath() };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        psi.Environment["AL_PTY_TEST"] = "žluťoučký";
        return psi;
    }

    [Fact]
    public async Task Process_output_with_unicode_and_exit_code_come_back()
    {
        var output = new StringBuilder();
        var exited = new TaskCompletionSource<int>();
        using var pty = PseudoConsole.Start(Cmd("/c", "echo hello %AL_PTY_TEST% & exit 3"), 80, 25);
        pty.Output += s =>
        {
            lock (output)
            {
                output.Append(s);
            }
        };
        pty.Exited += code => exited.TrySetResult(code);

        (await exited.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken)).Should().Be(3);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        lock (output)
        {
            output.ToString().Should().Contain("hello žluťoučký");
        }
    }

    [Fact]
    public async Task Agent_console_posts_output_takes_input_and_reports_exit()
    {
        var posted = new List<string>();
        using var host = new UiHost(json =>
        {
            lock (posted)
            {
                posted.Add(json);
            }
        });
        using var console = new AgentConsole(host, () => Cmd("/q", "/k"));
        console.Start(100, 30).Should().BeTrue();
        console.Start(100, 30).Should().BeFalse("one console per window");
        console.Input("echo ping-%AL_PTY_TEST%\r");
        console.Input("exit 0\r");

        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (console.Running && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        console.Running.Should().BeFalse();
        await Task.Delay(300, TestContext.Current.CancellationToken);
        List<JsonNode> messages;
        lock (posted)
        {
            messages = posted.Select(p => JsonNode.Parse(p)!).ToList();
        }

        string.Concat(messages.Where(m => (string?)m["type"] == AgentConsole.OutputMessage).Select(m => (string?)m["payload"]!["data"]))
            .Should().Contain("ping-žluťoučký");
        messages.Should().Contain(m => (string?)m["type"] == AgentConsole.ExitMessage && (int)m["payload"]!["code"]! == 0);
    }

    [Theory]
    [InlineData("a", "a")]
    [InlineData("a b", "\"a b\"")]
    [InlineData("", "\"\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData(@"C:\dir with space\", "\"C:\\dir with space\\\\\"")]
    public void Command_line_quoting_follows_windows_rules(string arg, string quoted) =>
        PseudoConsole.CommandLine("x", [arg]).Should().Be("x " + quoted);
}
