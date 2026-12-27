using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;

namespace Aedilis.Engine;

/// <summary>One window for each Windows session, account and kind of rights (card 4285 A): the first program to start holds a name; a second one hands the page
/// it was asked for to the first, through a pipe that only the same user can use, and ends. The message is a page's name and nothing
/// else; the first program reads it as a name and shows that page, or the default one for a name it does not know.
/// A program started with administrator rights and one started without cannot use each other's pipe (Windows refuses it), so each
/// kind has its own name and its own window.</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipe;
    private readonly CancellationTokenSource _stop = new();

    /// <param name="name">What the instances share: one name, one window.</param>
    public SingleInstance(string name) : this(name, IsElevated)
    {
    }

    internal SingleInstance(string name, bool elevated)
    {
        using var identity = WindowsIdentity.GetCurrent();
        // a program of another account in the same session (Run as another user) may not touch this one's mutex or pipe
        name = $"{name}{(elevated ? "-admin" : "")}-{identity.User}";
        _mutex = new Mutex(true, @"Local\" + name, out bool created);
        IsFirst = created;
        _pipe = $"{name}-{Process.GetCurrentProcess().SessionId}";
    }

    /// <summary>True when no other program holds the name: this one is the window.</summary>
    public bool IsFirst { get; }

    internal string PipeName => _pipe;

    public static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// <summary>Starts listening. Each message a second program sends is given to <paramref name="onMessage"/> on a thread of its own.</summary>
    public void Listen(Action<string> onMessage) => _ = Task.Run(async () =>
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(_pipe, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(_stop.Token);
                using var reader = new StreamReader(server);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(2));
                if (await reader.ReadLineAsync(limit.Token) is { } message) onMessage(message);
            }
            catch (OperationCanceledException)
            {
                // stopped, or a program that connected and said nothing: wait for the next
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // a program that left half-way, or another one that holds the pipe's name: without the pause this would keep a processor core busy
                await Task.Delay(TimeSpan.FromSeconds(1), _stop.Token);
            }
        }
    });

    /// <summary>Hands a message to the first program. False when none is listening.</summary>
    public bool Send(string message, int waitMilliseconds = 3000)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(waitMilliseconds);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine(message);
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _mutex.Dispose();
    }
}
