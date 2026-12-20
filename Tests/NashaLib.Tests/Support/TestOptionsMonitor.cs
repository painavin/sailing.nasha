/*
 * Module Name
 *
 *      TestOptionsMonitor.cs
 *
 * Abstract
 *
 *      Tests: the test options monitor helper.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// A fixed IOptionsMonitor for tests that don't need change tokens.
using System;
using Microsoft.Extensions.Options;

namespace NashaLib.Tests;

internal sealed class TestOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    where T : class
{
    public T CurrentValue => value;

    public T Get(string? name) => value;

    public IDisposable? OnChange(Action<T, string?> listener) => null;
}
