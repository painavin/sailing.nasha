/*
 * Module Name
 *
 *      DomainPurityFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tech-stack.md section 2
 *
 * Abstract
 *
 *      Architecture guard: code under any Libs/NashaLib/** /Domain/ folder is
 *      pure rules and records, with no I/O, no clock, no environment and no
 *      reference to Storage or Sources code. Known exceptions are listed in
 *      AllowedExceptions with the reason, so each one is a visible decision.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace NashaLib.Tests;

public class DomainPurityFacts
{
    // "<path relative to Libs/NashaLib>|<rule name>" -> why it is allowed.
    // Empty means every Domain file is pure.
    private static readonly Dictionary<string, string> _allowedExceptions =
        new()
        {
            // StringReader over text already in memory: no file or network access.
            ["Logbook/Domain/ProjectSheetImport.cs|System.IO"] =
                "Parses CSV text with StringReader; no I/O.",

            // Plain records declared next to IPeopleDirectory (People/Storage);
            // they belong in People/Domain, which is a code move.
            [
                "Logbook/Domain/LogbookPeople.cs|uses Storage/Sources type PortalPerson"
            ] =
                "A plain record declared in People/Storage/IPeopleDirectory.cs.",
            [
                "People/Domain/PersonRecord.cs|uses Storage/Sources type PortalPerson"
            ] = "Same record.",
            [
                "People/Domain/PersonRecord.cs|uses Storage/Sources type PersonSignIn"
            ] =
                "A plain record declared in People/Storage/IPeopleDirectory.cs.",

            // The stored document type names are constants on a Cosmos class; the
            // rules read them instead of repeating the strings.
            [
                "Logbook/Domain/ReassignPersonRules.cs|uses Storage/Sources type CosmosDocumentMapping"
            ] = "Reads the document type constants.",
            [
                "Logbook/Domain/VerifyRules.cs|uses Storage/Sources type CosmosDocumentMapping"
            ] = "Reads the document type constants.",
            [
                "Logbook/Domain/VerifyRules.cs|uses Storage/Sources type StoredInstant"
            ] =
                "A pure converter that lives with the shared storage plumbing (Common/Storage).",
        };

    private static readonly (string Rule, Regex Pattern)[] _rules =
    [
        ("System.IO", new Regex(@"\bSystem\.IO\b")),
        ("System.Net", new Regex(@"\bSystem\.Net\b")),
        ("Azure", new Regex(@"(?<![\w.])Azure\.|\bMicrosoft\.Azure\.")),
        ("Microsoft.Data.Sqlite", new Regex(@"\bMicrosoft\.Data\.Sqlite\b")),
        (
            "System.Diagnostics.Process",
            new Regex(
                @"\bSystem\.Diagnostics\.Process\b|(?<![\w.])Process\.Start\b"
            )
        ),
        ("HttpClient", new Regex(@"\bHttpClient\b")),
        (
            "File/Directory/Path calls",
            new Regex(@"(?<![\w.])(File|Directory|Path)\.[A-Z]")
        ),
        ("DateTime clock", new Regex(@"\bDateTime(Offset)?\.(Now|UtcNow)\b")),
        (
            "Environment variable",
            new Regex(@"\bEnvironment\.GetEnvironmentVariable\b")
        ),
    ];

    private static string RepoRoot()
    {
        DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (
            dir is not null
            && !File.Exists(Path.Combine(dir.FullName, "global.json"))
        )
        {
            dir = dir.Parent;
        }

        return dir?.FullName
            ?? throw new InvalidOperationException(
                "global.json not found above the test output."
            );
    }

    // Code only: comments and string literals removed so a word in prose or
    // text cannot trip a rule.
    private static string CodeOf(string source) =>
        Regex.Replace(
            source,
            @"/\*[\s\S]*?\*/|//[^\n]*|""(?:\\.|[^""\\\n])*""",
            " "
        );

    private static List<string> LibFiles(string libRoot) =>
        [
            .. Directory
                .EnumerateFiles(libRoot, "*.cs", SearchOption.AllDirectories)
                .Where(file =>
                    !file.Contains(
                        $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal
                    )
                    && !file.Contains(
                        $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal
                    )
                ),
        ];

    private static bool IsUnder(string relative, string folder) =>
        relative
            .Split('/')
            .SkipLast(1)
            .Contains(folder, StringComparer.Ordinal);

    [Fact]
    public void DomainFoldersAreFoundAndHoldCode()
    {
        string libRoot = Path.Combine(RepoRoot(), "Libs", "NashaLib");
        List<string> domainFiles = LibFiles(libRoot)
            .Select(file =>
                Path.GetRelativePath(libRoot, file).Replace('\\', '/')
            )
            .Where(rel => IsUnder(rel, "Domain"))
            .ToList();

        Assert.True(
            domainFiles.Count >= 20,
            $"Only {domainFiles.Count} Domain files found; did the layout change?"
        );
    }

    [Fact]
    public void DomainCodeDoesNoIoReadsNoClockAndKnowsNothingOfStorageOrSources()
    {
        string libRoot = Path.Combine(RepoRoot(), "Libs", "NashaLib");
        Dictionary<string, string> files = LibFiles(libRoot)
            .ToDictionary(file =>
                Path.GetRelativePath(libRoot, file).Replace('\\', '/')
            );

        // Top-level type names declared in Storage/ and Sources/ folders:
        // Domain code may not name them.
        Regex declaration = new(
            @"^(?:public |internal )?(?:(?:sealed|static|abstract|partial|readonly) )*(?:class|record struct|record|struct|interface|enum) (\w+)",
            RegexOptions.Multiline
        );
        List<string> forbiddenTypes = files
            .Where(pair =>
                IsUnder(pair.Key, "Storage") || IsUnder(pair.Key, "Sources")
            )
            .SelectMany(pair =>
                declaration
                    .Matches(File.ReadAllText(pair.Value))
                    .Select(match => match.Groups[1].Value)
            )
            .Distinct()
            .ToList();

        List<string> found = new();
        foreach (
            (string? relative, string? path) in files
                .Where(pair => IsUnder(pair.Key, "Domain"))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
        )
        {
            string code = CodeOf(File.ReadAllText(path));
            foreach ((string? rule, Regex? pattern) in _rules)
            {
                if (pattern.IsMatch(code))
                {
                    found.Add($"{relative}|{rule}");
                }
            }

            foreach (
                string? typeName in forbiddenTypes.Where(name =>
                    Regex.IsMatch(code, $@"\b{Regex.Escape(name)}\b")
                )
            )
            {
                found.Add($"{relative}|uses Storage/Sources type {typeName}");
            }
        }

        List<string> unexpected = found
            .Where(entry => !_allowedExceptions.ContainsKey(entry))
            .ToList();
        List<string> stale = _allowedExceptions
            .Keys.Where(entry => !found.Contains(entry))
            .ToList();

        Assert.True(
            unexpected.Count == 0,
            "Domain code that does I/O, reads the clock or knows Storage/Sources:\n"
                + string.Join("\n", unexpected)
        );
        Assert.True(
            stale.Count == 0,
            "Allowed exceptions that no longer apply, remove them:\n"
                + string.Join("\n", stale)
        );
    }
}
