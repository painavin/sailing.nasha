/*
 * Module Name
 *
 *      DesignCitationFacts.cs
 *
 * Reference
 *
 *      docs/features.md
 *
 * Abstract
 *
 *      Guards the flow feature -> architecture document -> code
 *      (docs/features.md): every architecture document and section that code,
 *      tests and docs cite exists, and nothing cites a retired document, a
 *      numbered decision or a requirement id.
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

public sealed partial class DesignCitationFacts
{
    private static readonly string[] _skipDirectories =
    [
        ".git",
        "node_modules",
        "Build",
        "dist",
        ".nasha-data",
        ".astro",
        "bin",
        "obj",
        "test-results",
        "playwright-report",
        ".claude/worktrees",
        ".claude/progress",
        ".playwright-mcp",
        ".vscode",
    ];

    // The open items list names old items by their old words; the generated API
    // files and the lockfile are not ours to edit.
    private static readonly string[] _skipFiles =
    [
        "docs/instructions/open-items.md",
        "docs/instructions/closed-items.md",
        "Webs/NashaSite/pnpm-lock.yaml",
        "Webs/NashaSite/src/api/openapi.json",
        "Webs/NashaSite/src/api/schema.d.ts",
        "Tests/NashaLib.Tests/Common/DesignCitationFacts.cs",
    ];

    // The import sheet's own priority column (P1 to P4) is data, not a
    // requirement.
    private static readonly string[] _idSkipFiles =
    [
        "docs/guides/import-projects.md",
    ];

    private static readonly string[] _extensions =
    [
        ".cs",
        ".ts",
        ".tsx",
        ".md",
        ".astro",
        ".bicep",
        ".sh",
        ".yml",
        ".yaml",
        ".toml",
        ".css",
        ".targets",
        ".ps1",
        ".mjs",
    ];

    [GeneratedRegex(
        @"(?:docs/architecture/)?(?<doc>(?:[a-z]+/)?[a-z0-9\-]+\.md) sections? (?<secs>\d+(?:\.\d+)?(?:(?:, | and | to )\d+(?:\.\d+)?)*)"
    )]
    private static partial Regex SectionCitation();

    [GeneratedRegex(
        @"(?<doc>docs/(?:architecture(?:/[a-z]+)?/[a-z0-9\-]+|features)\.md)#(?<anchor>[\w\-]+)"
    )]
    private static partial Regex AnchorCitation();

    [GeneratedRegex(
        @"decisions?\s*#\s*\d|decisions[/]README|requirements[.]md|#decision-\d",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex RetiredCitation();

    [GeneratedRegex(
        @"(?<![A-Za-z0-9_#./:\-%])(?:A\d{1,2}|B[1-7]|C(?:\d|10)|CR[1-7]|F[1-7]|L(?:\d|1[0-2])|LP\d{1,2}|N\d{1,2}|Q\d{1,2}|S(?:\d|1[01])|T(?:\d|1[01])|X[1-7]|P[1-7]|M[1-6])(?![A-Za-z0-9_])"
    )]
    private static partial Regex RequirementId();

    [GeneratedRegex(@"\d+(?:\.\d+)?")]
    private static partial Regex SectionNumber();

    [GeneratedRegex(@"^#{1,6}\s+(?<text>.+?)\s*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^#{2,4}\s+(?<number>\d+(?:\.\d+)?)\.?\s")]
    private static partial Regex NumberedHeading();

    [GeneratedRegex(@"<a id=""(?<id>[^""]+)""")]
    private static partial Regex ExplicitAnchor();

    private static string RepoRoot()
    {
        for (
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent
        )
        {
            if (
                File.Exists(Path.Combine(directory.FullName, "global.json"))
                && Directory.Exists(Path.Combine(directory.FullName, "docs"))
            )
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException(
            "The repository root (global.json and docs) is not above the test assembly."
        );
    }

    private static IEnumerable<string> Files(string root, string directory)
    {
        foreach (string file in Directory.EnumerateFiles(directory))
        {
            if (
                _extensions.Contains(
                    Path.GetExtension(file),
                    StringComparer.Ordinal
                )
            )
            {
                yield return file;
            }
        }

        foreach (string child in Directory.EnumerateDirectories(directory))
        {
            string relative = Path.GetRelativePath(root, child)
                .Replace('\\', '/');
            if (
                !_skipDirectories.Any(skip =>
                    relative == skip
                    || relative.EndsWith("/" + skip, StringComparison.Ordinal)
                    || relative.StartsWith(skip + "/", StringComparison.Ordinal)
                )
            )
            {
                foreach (string file in Files(root, child))
                {
                    yield return file;
                }
            }
        }
    }

    private static IEnumerable<(string Relative, string[] Lines)> Scanned(
        string root
    ) =>
        Files(root, root)
            .Select(file =>
                (
                    Relative: Path.GetRelativePath(root, file)
                        .Replace('\\', '/'),
                    File: file
                )
            )
            .Where(entry =>
                !_skipFiles.Contains(entry.Relative, StringComparer.Ordinal)
            )
            .Select(entry => (entry.Relative, File.ReadAllLines(entry.File)));

    // GitHub's heading slugs: lower case, punctuation dropped, spaces to
    // hyphens, a repeat gets -1, -2.
    private static HashSet<string> Anchors(string path)
    {
        HashSet<string> anchors = new(StringComparer.Ordinal);
        Dictionary<string, int> seen = new(StringComparer.Ordinal);
        bool inFence = false;
        foreach (string line in File.ReadAllLines(path))
        {
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                inFence = !inFence;
            }

            foreach (
                Match explicitAnchor in ExplicitAnchor()
                    .Matches(line)
                    .Cast<Match>()
            )
            {
                anchors.Add(explicitAnchor.Groups["id"].Value);
            }

            Match heading = Heading().Match(line);
            if (inFence || !heading.Success)
            {
                continue;
            }

            string slug = new string(
                heading
                    .Groups["text"]
                    .Value.Replace("`", string.Empty, StringComparison.Ordinal)
                    .ToLowerInvariant()
                    .Where(character =>
                        char.IsLetterOrDigit(character)
                        || character is ' ' or '-' or '_'
                    )
                    .ToArray()
            ).Replace(' ', '-');
            int count = seen.GetValueOrDefault(slug);
            seen[slug] = count + 1;
            anchors.Add(count == 0 ? slug : $"{slug}-{count}");
        }

        return anchors;
    }

    private static HashSet<string> Sections(string path) =>
        File.ReadAllLines(path)
            .Select(line => NumberedHeading().Match(line))
            .Where(match => match.Success)
            .Select(match => match.Groups["number"].Value)
            .ToHashSet(StringComparer.Ordinal);

    [Fact]
    public void EveryCitedArchitectureDocumentSectionAndAnchorExists()
    {
        string root = RepoRoot();
        string architecture = Path.Combine(root, "docs", "architecture");
        Dictionary<string, HashSet<string>> sections = new(
            StringComparer.Ordinal
        );
        Dictionary<string, HashSet<string>> anchors = new(
            StringComparer.Ordinal
        );
        List<string> bad = new();
        foreach ((string relative, string[] lines) in Scanned(root))
        {
            for (int lineIdx = 0; lineIdx < lines.Length; lineIdx++)
            {
                string line = lines[lineIdx];
                foreach (
                    Match citation in SectionCitation()
                        .Matches(line)
                        .Cast<Match>()
                )
                {
                    string doc = citation.Groups["doc"].Value;
                    string path = Path.Combine(architecture, doc);
                    bool explicitPath = citation.Value.StartsWith(
                        "docs/architecture/",
                        StringComparison.Ordinal
                    );
                    if (!File.Exists(path))
                    {
                        // A bare name may be a plan, a guide or a runbook; only
                        // a path into docs/architecture must exist.
                        if (explicitPath)
                        {
                            bad.Add(
                                $"{relative}:{lineIdx + 1}: {citation.Value} (no such architecture document)"
                            );
                        }

                        continue;
                    }

                    if (!sections.TryGetValue(doc, out HashSet<string>? known))
                    {
                        known = Sections(path);
                        sections[doc] = known;
                    }

                    foreach (
                        Match number in SectionNumber()
                            .Matches(citation.Groups["secs"].Value)
                            .Cast<Match>()
                    )
                    {
                        if (!known.Contains(number.Value))
                        {
                            bad.Add(
                                $"{relative}:{lineIdx + 1}: {doc} has no section {number.Value}"
                            );
                        }
                    }
                }

                foreach (
                    Match citation in AnchorCitation()
                        .Matches(line)
                        .Cast<Match>()
                )
                {
                    string doc = citation.Groups["doc"].Value;
                    string path = Path.Combine(
                        root,
                        doc.Replace('/', Path.DirectorySeparatorChar)
                    );
                    if (!File.Exists(path))
                    {
                        bad.Add(
                            $"{relative}:{lineIdx + 1}: {doc} does not exist"
                        );
                        continue;
                    }

                    if (!anchors.TryGetValue(doc, out HashSet<string>? known))
                    {
                        known = Anchors(path);
                        anchors[doc] = known;
                    }

                    if (!known.Contains(citation.Groups["anchor"].Value))
                    {
                        bad.Add(
                            $"{relative}:{lineIdx + 1}: {doc} has no heading #{citation.Groups["anchor"].Value}"
                        );
                    }
                }
            }
        }

        Assert.True(
            bad.Count == 0,
            "Cite a document and a section or heading that exist:\n"
                + string.Join("\n", bad)
        );
    }

    [Fact]
    public void NothingCitesARetiredDocumentANumberedDecisionOrARequirementId()
    {
        string root = RepoRoot();
        List<string> found = new();
        foreach ((string relative, string[] lines) in Scanned(root))
        {
            bool markdown = relative.EndsWith(".md", StringComparison.Ordinal);
            bool idsAllowed = _idSkipFiles.Contains(
                relative,
                StringComparer.Ordinal
            );
            for (int lineIdx = 0; lineIdx < lines.Length; lineIdx++)
            {
                string line = lines[lineIdx];
                string trimmed = line.TrimStart();

                // An id is checked in prose and in comments only: SVG path
                // data, format specifiers and CSV priorities live in code
                // lines.
                bool prose =
                    markdown
                    || trimmed.StartsWith("//", StringComparison.Ordinal)
                    || trimmed.StartsWith('*')
                    || trimmed.StartsWith('#')
                    || trimmed.StartsWith("<!--", StringComparison.Ordinal)
                    || trimmed.StartsWith("{/*", StringComparison.Ordinal);
                if (
                    RetiredCitation().IsMatch(line)
                    || (prose && !idsAllowed && RequirementId().IsMatch(line))
                )
                {
                    found.Add(
                        $"{relative}:{lineIdx + 1}: {trimmed[..Math.Min(trimmed.Length, 120)]}"
                    );
                }
            }
        }

        Assert.True(
            found.Count == 0,
            "Cite the architecture document and section instead (docs/architecture/<folder>/<document>.md section N), never a decision number, a requirement id or a retired document:\n"
                + string.Join("\n", found)
        );
    }

    private static readonly string[] _codeExtensions =
    [
        ".cs",
        ".ts",
        ".tsx",
        ".astro",
        ".mjs",
    ];

    [GeneratedRegex(@"^\s*\*\s+[A-Z][A-Za-z ]*$")]
    private static partial Regex HeaderHeading();

    private static bool CitesArchitecture(string line, string root)
    {
        if (line.Contains("docs/architecture/", StringComparison.Ordinal))
        {
            return true;
        }

        return SectionCitation()
            .Matches(line)
            .Cast<Match>()
            .Any(match =>
                File.Exists(
                    Path.Combine(
                        root,
                        "docs",
                        "architecture",
                        match.Groups["doc"].Value
                    )
                )
            );
    }

    [Fact]
    public void CodeCitesItsArchitectureDocumentsInTheHeaderReferenceBlockOnly()
    {
        string root = RepoRoot();
        List<string> found = new();
        foreach ((string relative, string[] lines) in Scanned(root))
        {
            if (
                !_codeExtensions.Contains(
                    Path.GetExtension(relative),
                    StringComparer.Ordinal
                )
            )
            {
                continue;
            }

            bool inHeader = false;
            bool headerDone = false;
            bool inReference = false;
            for (int lineIdx = 0; lineIdx < lines.Length; lineIdx++)
            {
                string line = lines[lineIdx];
                string trimmed = line.TrimStart();
                if (
                    !headerDone
                    && !inHeader
                    && lineIdx < 6
                    && trimmed.StartsWith("/*", StringComparison.Ordinal)
                    && !trimmed.Contains("*/", StringComparison.Ordinal)
                )
                {
                    inHeader = true;
                    continue;
                }

                bool citation = CitesArchitecture(line, root);
                if (inHeader)
                {
                    if (trimmed.StartsWith("*/", StringComparison.Ordinal))
                    {
                        inHeader = false;
                        headerDone = true;
                        continue;
                    }

                    if (HeaderHeading().IsMatch(line))
                    {
                        inReference =
                            trimmed.TrimStart('*', ' ') == "Reference";
                        continue;
                    }

                    if (citation && !inReference)
                    {
                        found.Add(
                            $"{relative}:{lineIdx + 1}: a citation outside the Reference block: {trimmed[..Math.Min(trimmed.Length, 100)]}"
                        );
                    }

                    continue;
                }

                bool comment =
                    trimmed.StartsWith("//", StringComparison.Ordinal)
                    || trimmed.StartsWith("{/*", StringComparison.Ordinal)
                    || trimmed.StartsWith("/*", StringComparison.Ordinal)
                    || trimmed.StartsWith("* ", StringComparison.Ordinal);
                if (comment && citation)
                {
                    found.Add(
                        $"{relative}:{lineIdx + 1}: a citation in a comment: {trimmed[..Math.Min(trimmed.Length, 100)]}"
                    );
                }
            }
        }

        Assert.True(
            found.Count == 0,
            "Cite architecture documents once, in the file header's Reference block (docs/architecture/<folder>/<document>.md section N, one per line), not in comments:\n"
                + string.Join("\n", found)
        );
    }
}
