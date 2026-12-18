/*
 * Module Name
 *
 *      NashaConsole.cs
 *
 * Abstract
 *
 *      The console as an injected service, so commands and the production guard
 *      can be tested.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace NashaLib.Common;

public interface INashaConsole
{
    // False when stdin is redirected (pipes, CI), so nobody can be asked to
    // confirm.
    bool IsInputInteractive { get; }

    // Columns to wrap to; 100 when there is no terminal (redirected output).
    int Width { get; }

    TextWriter Out { get; }

    TextWriter Error { get; }

    ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken);
}

public sealed class SystemConsole : INashaConsole
{
    public const int DefaultWidth = 100;

    public bool IsInputInteractive => !Console.IsInputRedirected;

    public int Width
    {
        get
        {
            try
            {
                return Console.WindowWidth is > 0 and int width
                    ? width
                    : DefaultWidth;
            }
            catch (IOException)
            {
                return DefaultWidth;
            }
        }
    }

    public TextWriter Out => Console.Out;

    public TextWriter Error => Console.Error;

    public ValueTask<string?> ReadLineAsync(
        CancellationToken cancellationToken
    ) => Console.In.ReadLineAsync(cancellationToken);
}
