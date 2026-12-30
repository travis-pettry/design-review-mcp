namespace DesignReviewMcp;

public static class NodeCommand
{
    public static string FindNpm()
    {
        foreach (var path in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (!Path.IsPathFullyQualified(path))
            {
                continue;
            }

            var cli = Path.Combine(path, "node_modules", "npm", "bin", "npm-cli.js");
            if (File.Exists(cli))
            {
                return cli;
            }

            var npm = Path.Combine(path, "npm");
            if (!OperatingSystem.IsWindows() && File.Exists(npm))
            {
                return npm;
            }
        }

        throw new FileNotFoundException("Set Review:Updates:NpmCli to npm-cli.js.");
    }

    public static async Task<string> Run(string cwd, CancellationToken ct, params string[] args)
    {
        using var process = Child.Start("node", cwd, args);
        try
        {
            process.StandardInput.Close();

            var output = process.StandardOutput.ReadToEndAsync(ct);
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, ct);
            await process.WaitForExitAsync(ct);
            await errors;

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException("Command failed.");
            }

            return await output;
        }
        finally
        {
            Child.Stop(process);
        }
    }
}
