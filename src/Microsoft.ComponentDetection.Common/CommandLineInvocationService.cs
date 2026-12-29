#nullable disable
namespace Microsoft.ComponentDetection.Common;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.ComponentDetection.Common.Telemetry.Records;
using Microsoft.ComponentDetection.Contracts;

/// <inheritdoc/>
internal class CommandLineInvocationService : ICommandLineInvocationService
{
    private const string BatchCharactersRequiringQuotes = " \t&|<>^(),;=\"";
    private const string BatchLauncherCharactersRequiringQuotes = " \t&^(),;=";

    private readonly IDictionary<string, string> commandLocatableCache = new ConcurrentDictionary<string, string>();

    /// <inheritdoc/>
    public async Task<bool> CanCommandBeLocatedAsync(string command, IEnumerable<string> additionalCandidateCommands = null, DirectoryInfo workingDirectory = null, params string[] parameters)
    {
        return await this.CanCommandBeLocatedAsync(command, additionalCandidateCommands, workingDirectory, CancellationToken.None, parameters);
    }

    /// <inheritdoc/>
    public async Task<bool> CanCommandBeLocatedAsync(
        string command,
        IEnumerable<string> additionalCandidateCommands,
        DirectoryInfo workingDirectory,
        CancellationToken cancellationToken,
        params string[] parameters)
    {
        cancellationToken.ThrowIfCancellationRequested();
        additionalCandidateCommands ??= [];
        parameters ??= [];
        var allCommands = new[] { command }.Concat(additionalCandidateCommands);
        if (!this.commandLocatableCache.TryGetValue(command, out var validCommand))
        {
            foreach (var commandToTry in allCommands)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var record = new CommandLineInvocationTelemetryRecord();

                try
                {
                    var result = await RunProcessAsync(commandToTry, parameters, workingDirectory, cancellationToken);
                    record.Track(result, commandToTry, parameters);

                    if (result.ExitCode == 0)
                    {
                        this.commandLocatableCache[command] = validCommand = commandToTry;
                        break;
                    }
                }
                catch (Exception ex) when (ex is Win32Exception || ex is FileNotFoundException || ex is PlatformNotSupportedException)
                {
                    // When we get an exception indicating the command cannot be found.
                    record.Track(ex, commandToTry, parameters);
                }
            }
        }

        return !string.IsNullOrWhiteSpace(validCommand);
    }

    /// <inheritdoc/>
    public async Task<CommandLineExecutionResult> ExecuteCommandAsync(
        string command,
        IEnumerable<string> additionalCandidateCommands = null,
        DirectoryInfo workingDirectory = null,
        CancellationToken cancellationToken = default,
        params string[] parameters)
    {
        var isCommandLocatable = await this.CanCommandBeLocatedAsync(command, additionalCandidateCommands, workingDirectory, cancellationToken, parameters);
        if (!isCommandLocatable)
        {
            throw new InvalidOperationException(
                $"{nameof(this.ExecuteCommandAsync)} was called with a command that could not be located: `{command}`!");
        }

        if (workingDirectory != null && !Directory.Exists(workingDirectory.FullName))
        {
            throw new InvalidOperationException(
                $"{nameof(this.ExecuteCommandAsync)} was called with a working directory that could not be located: `{workingDirectory.FullName}`");
        }

        using var record = new CommandLineInvocationTelemetryRecord();

        var pathToRun = this.commandLocatableCache[command];
        parameters ??= [];
        try
        {
            var result = await RunProcessAsync(pathToRun, parameters, workingDirectory, cancellationToken);
            record.Track(result, pathToRun, parameters);
            return result;
        }
        catch (Exception ex)
        {
            record.Track(ex, pathToRun, parameters);
            throw;
        }
    }

    /// <inheritdoc/>
    public bool IsCommandLineExecution()
    {
        return true;
    }

    /// <inheritdoc/>
    public async Task<bool> CanCommandBeLocatedAsync(string command, IEnumerable<string> additionalCandidateCommands = null, params string[] parameters)
    {
        return await this.CanCommandBeLocatedAsync(command, additionalCandidateCommands, workingDirectory: null, parameters);
    }

    /// <inheritdoc/>
    public async Task<CommandLineExecutionResult> ExecuteCommandAsync(string command, IEnumerable<string> additionalCandidateCommands = null, CancellationToken cancellationToken = default, params string[] parameters)
    {
        return await this.ExecuteCommandAsync(command, additionalCandidateCommands, workingDirectory: null, cancellationToken, parameters);
    }

    /// <inheritdoc/>
    public async Task<CommandLineExecutionResult> ExecuteCommandAsync(
        string command,
        IEnumerable<string> additionalCandidateCommands = null,
        DirectoryInfo workingDirectory = null,
        params string[] parameters)
    {
        return await this.ExecuteCommandAsync(command, additionalCandidateCommands, workingDirectory, CancellationToken.None, parameters);
    }

    /// <inheritdoc/>
    public async Task<CommandLineExecutionResult> ExecuteCommandAsync(string command, IEnumerable<string> additionalCandidateCommands = null, params string[] parameters)
    {
        return await this.ExecuteCommandAsync(command, additionalCandidateCommands, workingDirectory: null, CancellationToken.None, parameters);
    }

    private static ProcessStartInfo CreateStartInfo(string fileName, string[] parameters, DirectoryInfo workingDirectory)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };

        if (workingDirectory != null)
        {
            startInfo.WorkingDirectory = workingDirectory.FullName;
        }

        if (!OperatingSystem.IsWindows())
        {
            // If a script attempts to find its location using "%dp0", that can return the wrong path (current
            // working directory) unless the script is run via "cmd /C".  An example is "ant.bat".
            if (fileName.EndsWith(".cmd") || fileName.EndsWith(".bat"))
            {
                startInfo.FileName = "cmd.exe";
                startInfo.ArgumentList.Add("/C");
                startInfo.ArgumentList.Add(fileName);
            }

            foreach (var argument in parameters)
            {
                startInfo.ArgumentList.Add(argument);
            }
        }
        else if (IsBatchFile(fileName.TrimEnd(' ', '.')))
        {
            // Batch files run through cmd.exe, which splits arguments and interprets metacharacters with its own rules
            // rather than the C runtime rules ProcessStartInfo.ArgumentList escapes for. Arguments are quoted whenever
            // cmd.exe would otherwise split or interpret them, which keeps metacharacters literal; cmd.exe still expands
            // %VAR% inside quotes and has no escape for it.
            //
            // The command line is built by hand because ArgumentList cannot express what cmd /C needs: with /S, cmd.exe
            // strips exactly the first and last quote after /C, so the launcher and its arguments are wrapped in one
            // extra pair of quotes. The launcher is resolved by cmd.exe and only quoted when its path requires it,
            // because a quoted launcher found on PATH breaks %~dp0. The launcher runs via cmd /C rather than being
            // started directly so %~dp0 resolves to the launcher's directory (ant.bat, for example, relies on this).
            var batchArguments = string.Join(" ", parameters.Select(QuoteBatchArgument));
            var launcher = fileName.Any(BatchLauncherCharactersRequiringQuotes.Contains) ? $"\"{fileName}\"" : fileName;
            startInfo.FileName = "cmd.exe";
            startInfo.Arguments = $"/S /C \"{launcher} {batchArguments}\"";
        }
        else if (IsCommandShell(fileName))
        {
            // Explicit cmd invocations accept trusted shell syntax, not untrusted arguments.
            startInfo.Arguments = string.Join(" ", parameters);
        }
        else
        {
            foreach (var argument in parameters)
            {
                startInfo.ArgumentList.Add(argument);
            }
        }

        return startInfo;
    }

    private static bool IsBatchFile(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        return extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) || extension.Equals(".bat", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCommandShell(string fileName)
    {
        var name = Path.GetFileName(fileName);
        return name.Equals("cmd", StringComparison.OrdinalIgnoreCase) || name.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static string QuoteBatchArgument(string argument)
    {
        argument ??= string.Empty;
        if (argument.Length > 0 && !argument.Any(BatchCharactersRequiringQuotes.Contains))
        {
            return argument;
        }

        // Doubling embedded quotes keeps cmd.exe's quote state balanced so metacharacters after them stay literal.
        // Launchers that forward %* to a native program would otherwise make it treat the closing quote as escaped.
        var trailingBackslashes = argument.Length - argument.TrimEnd('\\').Length;
        return $"\"{argument.Replace("\"", "\"\"")}{new string('\\', trailingBackslashes)}\"";
    }

    private static Task<CommandLineExecutionResult> RunProcessAsync(string fileName, string[] parameters, DirectoryInfo workingDirectory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tcs = new TaskCompletionSource<CommandLineExecutionResult>();
        var process = new Process
        {
            StartInfo = CreateStartInfo(fileName, parameters, workingDirectory),
            EnableRaisingEvents = true,
        };

        var errorText = string.Empty;
        var stdOutText = string.Empty;

        var t1 = new Task(() =>
        {
            errorText = process.StandardError.ReadToEnd();
        });
        var t2 = new Task(() =>
        {
            stdOutText = process.StandardOutput.ReadToEnd();
        });

        process.Exited += (sender, args) =>
        {
            Task.WaitAll(t1, t2);
            tcs.TrySetResult(new CommandLineExecutionResult { ExitCode = process.ExitCode, StdErr = errorText, StdOut = stdOutText });
            process.Dispose();
        };

        process.Start();
        t1.Start();
        t2.Start();

        cancellationToken.Register(() =>
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // swallow invalid operations, which indicate that there is no process associated with
                // the process object, and therefore nothing to kill
                // https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.kill?view=net-8.0#system-diagnostics-process-kill
                return;
            }
        });

        return tcs.Task.WaitAsync(cancellationToken);
    }
}
