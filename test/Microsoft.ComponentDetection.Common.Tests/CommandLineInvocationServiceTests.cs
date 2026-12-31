#nullable disable
namespace Microsoft.ComponentDetection.Common.Tests;

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
[TestCategory("Governance/All")]
[TestCategory("Governance/ComponentDetection")]
public class CommandLineInvocationServiceTests
{
    private CommandLineInvocationService commandLineService;

    [TestInitialize]
    public void TestInitialize()
    {
        this.commandLineService = new CommandLineInvocationService();
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task ShowsCmdExeAsExecutableAsync()
    {
        var result = await this.commandLineService.CanCommandBeLocatedAsync("cmd.exe", default, "/C");
        result.Should().BeTrue();
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task NativeExecutable_ReceivesPathAsOneArgumentAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        var fileName = Path.Combine(directory.FullName, "project & resources.txt");
        try
        {
            await File.WriteAllTextAsync(fileName, "expected content");
            var findstr = Path.Combine(Environment.SystemDirectory, "findstr.exe");

            var result = await this.commandLineService.ExecuteCommandAsync(findstr, workingDirectory: directory, cancellationToken: default, parameters: ["/L", "expected", fileName]);

            result.StdOut.Trim().Should().Be("expected content");
        }
        finally
        {
            File.Delete(fileName);
            directory.Delete();
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task BatchLauncher_PreservesSpacesInPathAndArgumentAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        var launcher = Path.Combine(directory.FullName, "batch launcher.CMD");
        try
        {
            await File.WriteAllTextAsync(launcher, "@echo \"%~1\"%~2\r\n");

            var result = await this.commandLineService.ExecuteCommandAsync(launcher, workingDirectory: null, cancellationToken: default, parameters: ["path with spaces", string.Empty]);

            result.StdOut.Trim().Should().Be("\"path with spaces\"");
        }
        finally
        {
            File.Delete(launcher);
            directory.Delete();
        }
    }

    [TestMethod]
    [DataRow(@"C:\Users\RUNNER~1\AppData")]
    [DataRow(@"C:\Program Files (x86)\it's #1 $[x]{y}")]
    [OSCondition(OperatingSystems.Windows)]
    public async Task BatchLauncher_AcceptsCommonPathCharactersAsync(string argument)
    {
        var directory = Directory.CreateTempSubdirectory();
        var launcher = Path.Combine(directory.FullName, "launcher.cmd");
        try
        {
            await File.WriteAllTextAsync(launcher, "@echo %~1\r\n");

            var result = await this.commandLineService.ExecuteCommandAsync(launcher, workingDirectory: null, cancellationToken: default, parameters: [argument]);

            result.StdOut.Trim().Should().Be(argument);
        }
        finally
        {
            File.Delete(launcher);
            directory.Delete();
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [DataRow("my project")]
    [DataRow("research&development")]
    [DataRow("project (1)")]
    [DataRow("tools^library")]
    [DataRow("team,tools")]
    [DataRow("team;tools")]
    [DataRow("team=tools")]
    public async Task BatchLauncher_ReceivesMavenPomPathAsOneArgumentAsync(string projectDirectory)
    {
        var directory = Directory.CreateTempSubdirectory("maven launcher ");
        var launcher = Path.Combine(directory.FullName, "mvn.cmd");
        var pom = Path.Combine(@"C:\projects", projectDirectory, "pom.xml");
        try
        {
            // Maven inspects positional arguments before forwarding them to Java.
            await File.WriteAllTextAsync(launcher, "@echo \"%~5\"\r\n@echo \"%~6\"\r\n");

            var result = await this.commandLineService.ExecuteCommandAsync(launcher, workingDirectory: null, cancellationToken: default, parameters: ["dependency:tree", "-B", "-DoutputFile=bcde.mvndeps", "-DoutputType=text", $"-f{pom}"]);

            result.StdOut.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Should().Equal($"\"-f{pom}\"", "\"\"");
        }
        finally
        {
            File.Delete(launcher);
            directory.Delete();
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task BatchLauncher_ForwardedArgumentsReachNativeProgramIntactAsync()
    {
        // pwsh parses its command line with the .NET runtime, which follows the same rules as the C runtime.
        var pwsh = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
            .Select(entry => Path.Combine(entry.Trim('"'), "pwsh.exe"))
            .FirstOrDefault(File.Exists);
        if (pwsh == null)
        {
            Assert.Inconclusive("pwsh.exe is required to observe arguments forwarded to a native program.");
        }

        var directory = Directory.CreateTempSubdirectory("launcher dir ");
        var launcher = Path.Combine(directory.FullName, "forward.cmd");
        var script = Path.Combine(directory.FullName, "print.ps1");
        try
        {
            await File.WriteAllTextAsync(script, "$args | ForEach-Object { \"<$_>\" }\r\n");
            await File.WriteAllTextAsync(launcher, $"@\"{pwsh}\" -NoProfile -NonInteractive -File \"%~dp0print.ps1\" %*\r\n");
            string[] arguments = [@"C:\example dir\pom.xml", "with spaces", "plain"];

            var result = await this.commandLineService.ExecuteCommandAsync(launcher, workingDirectory: null, cancellationToken: default, parameters: arguments);

            result.StdOut.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Should().Equal(arguments.Select(argument => $"<{argument}>"));
        }
        finally
        {
            File.Delete(launcher);
            File.Delete(script);
            directory.Delete();
        }
    }

    [TestMethod]
    [DoNotParallelize]
    [OSCondition(OperatingSystems.Windows)]
    public async Task BatchLauncher_OnPathResolvesItsOwnDirectoryAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        var launcher = Path.Combine(directory.FullName, "path-launcher-test.cmd");
        var path = Environment.GetEnvironmentVariable("PATH");
        try
        {
            await File.WriteAllTextAsync(launcher, "@echo %~dp0\r\n");
            Environment.SetEnvironmentVariable("PATH", $"{directory.FullName};{path}");

            var result = await this.commandLineService.ExecuteCommandAsync("path-launcher-test.cmd", workingDirectory: null, cancellationToken: default);

            result.StdOut.Trim().Should().Be(directory.FullName + Path.DirectorySeparatorChar);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", path);
            File.Delete(launcher);
            directory.Delete();
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task BatchLauncher_RelativePathResolvesFromWorkingDirectoryAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        var launcher = Path.Combine(directory.FullName, "relative-launcher.cmd");
        try
        {
            await File.WriteAllTextAsync(launcher, "@echo found\r\n");

            var result = await this.commandLineService.ExecuteCommandAsync(@".\relative-launcher.cmd", workingDirectory: directory, cancellationToken: default);

            result.StdOut.Trim().Should().Be("found");
        }
        finally
        {
            File.Delete(launcher);
            directory.Delete();
        }
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public async Task UppercaseCmdExtension_RunsDirectlyOutsideWindowsAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        var script = Path.Combine(directory.FullName, "tool.CMD");
        try
        {
            await File.WriteAllTextAsync(script, "#!/bin/sh\necho \"$1\"\n");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            var result = await this.commandLineService.ExecuteCommandAsync(script, workingDirectory: null, cancellationToken: default, parameters: ["path with spaces"]);

            result.StdOut.Trim().Should().Be("path with spaces");
        }
        finally
        {
            File.Delete(script);
            directory.Delete();
        }
    }

    [TestMethod]
    [DoNotParallelize]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public async Task LowercaseCmdExtension_RunsThroughCmdExeOutsideWindowsAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        var shell = Path.Combine(directory.FullName, "cmd.exe");
        var path = Environment.GetEnvironmentVariable("PATH");
        try
        {
            await File.WriteAllTextAsync(shell, "#!/bin/sh\nprintf '%s\\n' \"$@\"\n");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(shell, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            Environment.SetEnvironmentVariable("PATH", $"{directory.FullName}{Path.PathSeparator}{path}");

            var result = await this.commandLineService.ExecuteCommandAsync("tool.cmd", workingDirectory: null, cancellationToken: default, parameters: ["path with spaces"]);

            result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().Equal("/C", "tool.cmd", "path with spaces");
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", path);
            File.Delete(shell);
            directory.Delete();
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task FallbackWorksIfBadCommandsAreFirstAsync()
    {
        var result = await this.commandLineService.CanCommandBeLocatedAsync("57AB44A4-885A-47F4-866C-41417133B983", ["fakecommandexecutable.exe", "cmd.exe"], "/C");
        result.Should().BeTrue();
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task ReturnsFalseIfNoValidCommandIsFoundAsync()
    {
        var result = await this.commandLineService.CanCommandBeLocatedAsync("57AB44A4-885A-47F4-866C-41417133B983", ["fakecommandexecutable.exe"], "/C");
        result.Should().BeFalse();
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task ReturnsStandardOutputAsync()
    {
        var isLocated = await this.commandLineService.CanCommandBeLocatedAsync("cmd.exe", default, "/C");
        isLocated.Should().BeTrue();
        var taskResult = await this.commandLineService.ExecuteCommandAsync("cmd.exe", default, "/C echo Expected Output");
        taskResult.ExitCode.Should().Be(0);
        taskResult.StdErr.Should().Be(string.Empty);
        taskResult.StdOut.Replace(Environment.NewLine, string.Empty).Should().Be("Expected Output");
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task ExecutesCommandEvenWithLargeStdOutAsync()
    {
        var isLocated = await this.commandLineService.CanCommandBeLocatedAsync("cmd.exe", default, "/C");
        isLocated.Should().BeTrue();
        var largeStringBuilder = new StringBuilder();

        // Cmd.exe command limit is in the 8100s
        while (largeStringBuilder.Length < 8100)
        {
            largeStringBuilder.Append("Some sample text");
        }

        var taskResult = await this.commandLineService.ExecuteCommandAsync("cmd.exe", default, $"/C echo {largeStringBuilder}");
        taskResult.ExitCode.Should().Be(0);
        taskResult.StdErr.Should().Be(string.Empty);
        taskResult.StdOut.Length.Should()
            .BeGreaterThan(
                8099,
                taskResult.StdOut.Length < 100 ? $"Stdout was '{taskResult.StdOut}', which is shorter than 8100 chars" : $"Length was {taskResult.StdOut.Length}, which is less than 8100");
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task ExecutesCommandCapturingErrorOutputAsync()
    {
        var isLocated = await this.commandLineService.CanCommandBeLocatedAsync("cmd.exe", default, "/C");
        isLocated.Should().BeTrue();
        var largeStringBuilder = new StringBuilder();

        // Pick a command that is "too big" for cmd.
        while (largeStringBuilder.Length < 9000)
        {
            largeStringBuilder.Append("Some sample text");
        }

        var taskResult = await this.commandLineService.ExecuteCommandAsync("cmd.exe", default, $"/C echo {largeStringBuilder}");
        taskResult.ExitCode.Should().Be(1);
        taskResult.StdErr.Should().Contain("too long", $"Expected '{taskResult.StdErr}' to contain 'too long'");
        taskResult.StdOut.Should().BeEmpty();
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task ExecutesInAWorkingDirectoryAsync()
    {
        var isLocated = await this.commandLineService.CanCommandBeLocatedAsync("cmd.exe", default, "/C");
        isLocated.Should().BeTrue();
        var tempDirectoryPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var tempDirectory = Directory.CreateDirectory(tempDirectoryPath);

        var taskResult = await this.commandLineService.ExecuteCommandAsync("cmd.exe", default, workingDirectory: tempDirectory, "/C cd");
        taskResult.ExitCode.Should().Be(0);
        taskResult.StdOut.Should().Contain(tempDirectoryPath);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task ThrowsIfWorkingDirectoryDoesNotExistAsync()
    {
        var isLocated = await this.commandLineService.CanCommandBeLocatedAsync("cmd.exe", default, "/C");
        isLocated.Should().BeTrue();

        var tempDirectory = new DirectoryInfo(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));

        Func<Task> action = async () => await this.commandLineService.ExecuteCommandAsync("cmd.exe", default, workingDirectory: tempDirectory, "/C cd");

        await action.Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("ExecuteCommandAsync was called with a working directory that could not be located: *");
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task ColdCommand_ProbesOnceAndReusesTheCachedCommandAsync()
    {
        var marker = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var result = await this.commandLineService.ExecuteCommandAsync("cmd.exe", workingDirectory: null, cancellationToken: CancellationToken.None, parameters: ["/D", "/C", $"echo invocation>>\"{marker}\""]);

            result.ExitCode.Should().Be(0);
            (await File.ReadAllLinesAsync(marker)).Should().Equal("invocation", "invocation");

            result = await this.commandLineService.ExecuteCommandAsync("cmd.exe", workingDirectory: null, cancellationToken: CancellationToken.None, parameters: ["/D", "/C", $"echo invocation>>\"{marker}\""]);

            result.ExitCode.Should().Be(0);
            (await File.ReadAllLinesAsync(marker)).Should().Equal("invocation", "invocation", "invocation");
        }
        finally
        {
            File.Delete(marker);
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task CachedCommand_ReturnsNonzeroExitAsync()
    {
        (await this.commandLineService.CanCommandBeLocatedAsync("cmd.exe", default, "/C")).Should().BeTrue();
        var result = await this.commandLineService.ExecuteCommandAsync("cmd.exe", workingDirectory: null, cancellationToken: CancellationToken.None, parameters: ["/D", "/C", "exit 7"]);

        result.ExitCode.Should().Be(7);
    }

    [TestMethod]
    public async Task ExecuteCommand_PropagatesCancellationBeforeStartingAsync()
    {
        Func<Task> action = async () => await this.commandLineService.ExecuteCommandAsync("not-an-executable", workingDirectory: null, cancellationToken: new CancellationToken(true));

        await action.Should().ThrowAsync<OperationCanceledException>();
    }

    [TestMethod]
    public async Task AvailabilityProbe_PropagatesCancellationBeforeStartingAsync()
    {
        Func<Task> action = async () => await this.commandLineService.CanCommandBeLocatedAsync("not-an-executable", null, null, new CancellationToken(true));

        await action.Should().ThrowAsync<OperationCanceledException>();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [OSCondition(OperatingSystems.Windows)]
    public async Task ExecuteCommand_CancelsAvailabilityProbeAndCachedExecutionAsync(bool cached)
    {
        if (cached)
        {
            (await this.commandLineService.CanCommandBeLocatedAsync("cmd.exe", default, "/C")).Should().BeTrue();
        }

        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        Func<Task> action = async () => await this.commandLineService.ExecuteCommandAsync("cmd.exe", workingDirectory: null, cancellationToken: cancellation.Token, parameters: ["/D", "/C", "ping -n 30 127.0.0.1 >nul"]);

        await action.Should().ThrowAsync<OperationCanceledException>();
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task AvailabilityProbe_CancelsARunningProcessAsync()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        Func<Task> action = async () => await this.commandLineService.CanCommandBeLocatedAsync("cmd.exe", null, null, cancellation.Token, "/D", "/C", "ping -n 30 127.0.0.1 >nul");

        await action.Should().ThrowAsync<OperationCanceledException>();
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }
}
