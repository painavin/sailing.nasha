/*
 * Module Name
 *
 *      InMemoryLogbookStoreFacts.cs
 *
 * Abstract
 *
 *      The in-memory logbook store (Local and tests) keeps the shared store contract.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using NashaLib.Storage;
using NashaLib.Storage.InMemory;

namespace NashaLib.Tests;

public class InMemoryLogbookStoreFacts : LogbookStoreContract
{
    protected override ILogbookStore CreateStore() => new InMemoryLogbookStore();
}
