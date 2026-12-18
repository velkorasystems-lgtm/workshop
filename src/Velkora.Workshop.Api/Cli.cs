using Velkora.Workshop.Core.Data;

namespace Velkora.Workshop.Api;

/// <summary>
/// dotnet Velkora.Workshop.Api.dll migrate
/// dotnet Velkora.Workshop.Api.dll tenant-list     (the garages on this server, the address to open and the owner's login)
/// dotnet Velkora.Workshop.Api.dll tenant-add --slug greenauto --name "Green Auto Lanka" --hosts greenauto.velkora.lk
///     --owner-user owner --owner-name "Owner"   (the owner's password is read from the VW_OWNER_PASSWORD environment variable)
/// dotnet Velkora.Workshop.Api.dll tenant-hosts --slug greenauto --hosts greenauto.velkora.lk,greenauto.onrender.com
/// dotnet Velkora.Workshop.Api.dll support-login --slug greenauto   (makes or resets the Velkora support login, prints its password once;
///     refused when the owner switched it off or deleted it, unless --reactivate is given with his agreement)
/// </summary>
public static class Cli
{
    public static async Task RunAsync(IServiceProvider services, string[] args)
    {
        var provisioner = services.GetRequiredService<TenantProvisioner>();
        if (args[0] == "migrate")
        {
            await provisioner.MigrateAllAsync();
            Console.WriteLine("All garage databases are up to date.");
            return;
        }

        if (args[0] == "tenant-list")
        {
            await provisioner.EnsureControlAsync();
            var all = await provisioner.ListAsync();
            if (all.Count == 0) Console.WriteLine("No garages yet. Add one with tenant-add.");
            foreach (var t in all)
                Console.WriteLine($"{t.Slug,-12} {t.Name,-28} {string.Join(", ", t.Hosts)}   owner login: {t.Owner}{(t.IsActive ? "" : "   (switched off)")}");
            return;
        }

        string Arg(string name) =>
            Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : throw new ArgumentException($"Missing {name}");

        if (args[0] == "support-login")
        {
            var (garage, user, pass) = await provisioner.SupportLoginAsync(Arg("--slug"), args.Contains("--reactivate"));
            Console.WriteLine($"""
                Support login for {garage}
                  Username: {user}
                  Password: {pass}
                Write the password down now; it is not shown again. Running this again gives a new one and signs the old one out.
                The garage sees this login in Settings, marked Velkora support. The owner can switch it off.
                """);
            return;
        }

        if (args[0] == "tenant-hosts")
        {
            var changed = await provisioner.SetHostsAsync(Arg("--slug"),
                Arg("--hosts").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            Console.WriteLine($"{changed.Name} now opens on {string.Join(", ", changed.Hosts)}. The app picks it up within a minute.");
            return;
        }

        var password = Environment.GetEnvironmentVariable("VW_OWNER_PASSWORD")
                       ?? throw new ArgumentException("Set VW_OWNER_PASSWORD for the owner's first password.");
        var tenant = await provisioner.CreateAsync(new NewTenant(
            Arg("--slug"), Arg("--name"),
            Arg("--hosts").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Arg("--owner-user"), Arg("--owner-name"), password));
        Console.WriteLine($"Created garage {tenant.Name} in database {tenant.DatabaseName} for {string.Join(", ", tenant.Hosts)}.");
    }
}
