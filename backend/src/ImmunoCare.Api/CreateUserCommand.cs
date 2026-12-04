using System.Text;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;

namespace ImmunoCare.Api;

/// <summary>
/// Handles <c>--create-user --client DEMO --email name@example.com --name "Full Name" --role ADMINISTRATOR</c>:
/// creates a user with one role who signs in with a password, then exits without starting the HTTP server.
/// The password is typed at a hidden prompt (twice), never passed on the command line, so it does
/// not end up in shell history or process lists. This is how the first users of a new environment
/// are created; administrators then manage roles and access through /api/users.
/// </summary>
internal static class CreateUserCommand
{
    public const string Flag = "--create-user";

    public static async Task<int> RunAsync(IServiceProvider services, IReadOnlyList<string> arguments)
    {
        var client = ValueOf(arguments, "--client");
        var email = ValueOf(arguments, "--email");
        var name = ValueOf(arguments, "--name");
        var role = ValueOf(arguments, "--role");
        if (client is null || email is null || name is null || role is null)
        {
            Console.Error.WriteLine($"Usage: {Flag} --client <CLIENT CODE> --email <EMAIL> --name \"<FULL NAME>\" --role <ROLE CODE>");
            Console.Error.WriteLine($"Standard roles: {string.Join(", ", SystemRoles.All.Select(r => r.Code))}.");
            return 2;
        }

        Console.WriteLine($"Password rules: at least {PasswordPolicy.MinimumLength} characters; a passphrase is best.");
        var password = ReadPassword("Password: ");
        if (!Console.IsInputRedirected && ReadPassword("Repeat password: ") != password)
        {
            Console.Error.WriteLine("The passwords do not match. Nothing was changed.");
            return 1;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            await using var scope = services.CreateAsyncScope();
            var accounts = scope.ServiceProvider.GetRequiredService<IUserAccounts>();
            var result = await accounts.CreateAsync(new NewUser(client, email, name, password, role), timeout.Token);

            switch (result.Outcome)
            {
                case CreateUserOutcome.Created:
                    Console.WriteLine($"User {result.UserId} created in client {client.ToUpperInvariant()} with role {role.ToUpperInvariant()}.");
                    return 0;
                case CreateUserOutcome.ClientNotFound:
                    Console.Error.WriteLine($"No active client with code {client}. Nothing was changed.");
                    return 1;
                case CreateUserOutcome.RoleNotFound:
                    Console.Error.WriteLine($"Client {client.ToUpperInvariant()} has no role {role}. Standard roles: {string.Join(", ", SystemRoles.All.Select(r => r.Code))}. Nothing was changed.");
                    return 1;
                case CreateUserOutcome.InvalidEmail:
                    Console.Error.WriteLine("The email address is not valid. Nothing was changed.");
                    return 1;
                case CreateUserOutcome.EmailTaken:
                    Console.Error.WriteLine("A user with this email already exists. Nothing was changed.");
                    return 1;
                default:
                    Console.Error.WriteLine("The password is too weak. Nothing was changed.");
                    foreach (var problem in result.Problems ?? [])
                    {
                        Console.Error.WriteLine($"  - {problem}");
                    }

                    return 1;
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Creating the user failed ({exception.GetType().Name}).");
            return 1;
        }
    }

    private static string? ValueOf(IReadOnlyList<string> arguments, string name)
    {
        for (var i = 0; i < arguments.Count - 1; i++)
        {
            if (arguments[i] == name && !string.IsNullOrWhiteSpace(arguments[i + 1]))
            {
                return arguments[i + 1];
            }
        }

        return null;
    }

    /// <summary>Reads without echoing; from a pipe (automation), reads one line.</summary>
    private static string ReadPassword(string prompt)
    {
        if (Console.IsInputRedirected)
        {
            return Console.ReadLine() ?? "";
        }

        Console.Write(prompt);
        var password = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return password.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (password.Length > 0)
                {
                    password.Length--;
                }
            }
            else if (!char.IsControl(key.KeyChar))
            {
                password.Append(key.KeyChar);
            }
        }
    }
}
