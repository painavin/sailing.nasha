/*
 * Module Name
 *
 *      InMemoryLogbookStoreFacts.cs
 *
 * Abstract
 *
 *      The in-memory logbook store (Local and tests) keeps the shared store
 *      contract.
 *
 * Author
 *
 *      Navin Pai
 *
 */

using NashaLib.Logbook;

namespace NashaLib.Tests;

public class InMemoryLogbookStoreFacts : LogbookStoreContract
{
    protected override ILogbookStore CreateStore() =>
        new InMemoryLogbookStore();
}
