/*
 * Module Name
 *
 *      FakeConsole.cs
 *
 * Abstract
 *
 *      An INashaConsole with scripted input and captured output.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Tests;

internal sealed class FakeConsole(
    bool isInputInteractive,
    params string?[] inputLines
) : INashaConsole
{
    private readonly Queue<string?> _inputLines = new(inputLines);

    public bool IsInputInteractive { get; } = isInputInteractive;

    public int Width { get; set; } = 100;

    public int LinesRead { get; private set; }

    public StringWriter OutWriter { get; } = new();

    public StringWriter ErrorWriter { get; } = new();

    public TextWriter Out => OutWriter;

    public TextWriter Error => ErrorWriter;

    // Null once the script runs out, as Console.In does at end of input.
    public ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LinesRead++;
        return ValueTask.FromResult(
            _inputLines.Count > 0 ? _inputLines.Dequeue() : null
        );
    }
}
