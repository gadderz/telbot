using System.Text;

using Telbot.Core;
using Telbot.Telegram;

namespace Telbot.Windows;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        try
        {
            string rootDirectory = Directory.GetCurrentDirectory();
            string command = args.FirstOrDefault() switch
            {
                null => "",
                "--monitorar" => "--monitor",
                "--listar" => "--list-chats",
                "--topicos" => "--list-topics",
                "--validar" => "--validate",
                "--testar" => "--test-alert",
                var option => option,
            };
            if (args.Length > (command == "--list-topics" ? 2 : 1))
                throw new ArgumentException("Invalid option. Use --help.");
            switch (command)
            {
                case "--help" or "-h":
                    Console.WriteLine("Telbot [--monitor | --list-chats | --list-topics <group> | --validate | --test-alert]");
                    break;
                case "--validate":
                    var config = new AppConfiguration(rootDirectory);
                    _ = config.ApiId;
                    _ = config.ApiHash;
                    _ = config.Topics;
                    Console.WriteLine($"Configuration is valid. {config.Ids.Length} chats and {config.Filter.RuleCount} alert rules.");
                    break;
                case "--list-chats":
                case "--list-topics" when args.Length == 2 && !string.IsNullOrWhiteSpace(args[1]):
                    ApplicationConfiguration.Initialize();
                    ListTelegram(rootDirectory, args.ElementAtOrDefault(1));
                    break;
                case "--list-topics":
                    throw new ArgumentException("Specify a group alias, negative ID, name, or @username. For example, start.cmd --list-topics hardware.");
                case "--test-alert":
                    ApplicationConfiguration.Initialize();
                    using (var alert = new AlertWindow(DesktopNotificationSink.CreateExample())) Application.Run(alert);
                    break;
                case "" or "--monitor":
                    ApplicationConfiguration.Initialize();
                    using (var window = new MainWindow(rootDirectory, command == "--monitor")) Application.Run(window);
                    break;
                default:
                    throw new ArgumentException("Invalid option. Use --help.");
            }
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("Operation canceled.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Error: {AppConfiguration.DescribeError(error)}");
            return 1;
        }
    }

    private static void ListTelegram(string rootDirectory, string? query)
    {
        using var dispatcher = new Control();
        _ = dispatcher.Handle;
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelOperation = (_, update) =>
        {
            update.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancelOperation;
        try
        {
            var telegram = new TelegramMonitor(rootDirectory, (request, token) => LoginDialog.Prompt(dispatcher, null, request, token));
            var operation = Task.Run(async () =>
            {
                try
                {
                    Console.WriteLine("Connecting to Telegram…");
                    var config = new AppConfiguration(rootDirectory);
                    if (query is null)
                    {
                        foreach (var (id, name) in await telegram.ListAsync(config, cancellation.Token)) Console.WriteLine($"{id,16}  {name}");
                    }
                    else
                    {
                        var (id, name, topics) = await telegram.ListTopicsAsync(config, query, cancellation.Token);
                        Console.WriteLine($"{name} · Chat ID {id}");
                        foreach (var alias in config.Aliases.Where(item => item.Value == id).Select(item => item.Key))
                            Console.WriteLine($"Alias in config.toml · {alias}");
                        foreach (var (topic, title) in topics) Console.WriteLine($"{topic,16}  {title}");
                    }
                }
                finally
                {
                    dispatcher.BeginInvoke(Application.ExitThread);
                }
            });
            Application.Run();
            operation.GetAwaiter().GetResult();
        }
        finally
        {
            Console.CancelKeyPress -= cancelOperation;
        }
    }
}
