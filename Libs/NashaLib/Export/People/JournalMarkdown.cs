/*
 * Module Name
 *
 *      JournalMarkdown.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 6
 *      docs/architecture/content/posts.md section 7
 *
 * Abstract
 *
 *      Turns a post's TipTap JSON body into Markdown. A node or mark it does
 *      not know becomes a plain-text placeholder naming its type, never
 *      silence.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace NashaLib.Export;

internal static class JournalMarkdown
{
    public static string Convert(string bodyJson)
    {
        if (string.IsNullOrWhiteSpace(bodyJson))
        {
            return string.Empty;
        }

        JsonNode? root = JsonNode.Parse(bodyJson);
        StringBuilder text = new();
        if (root is JsonObject doc)
        {
            Blocks(doc, text, string.Empty);
        }
        else
        {
            text.Append(Placeholder("body"));
        }

        return text.ToString().TrimEnd('\n') + "\n";
    }

    private static void Blocks(
        JsonObject parent,
        StringBuilder text,
        string indent
    )
    {
        foreach (JsonNode? child in Children(parent))
        {
            if (child is JsonObject block)
            {
                Block(block, text, indent);
            }
        }
    }

    private static void Block(
        JsonObject block,
        StringBuilder text,
        string indent
    )
    {
        string type = Type(block);
        switch (type)
        {
            case "paragraph":
                text.Append(indent).Append(Inline(block)).Append("\n\n");
                break;
            case "heading":
                int level = Math.Clamp(
                    block["attrs"]?["level"]?.GetValue<int>() ?? 1,
                    1,
                    6
                );
                text.Append(indent)
                    .Append(new string('#', level))
                    .Append(' ')
                    .Append(Inline(block))
                    .Append("\n\n");
                break;
            case "bulletList":
            case "orderedList":
                List(block, text, indent, type == "orderedList");
                text.Append('\n');
                break;
            case "blockquote":
                StringBuilder quoted = new();
                Blocks(block, quoted, string.Empty);
                foreach (
                    string line in quoted.ToString().TrimEnd('\n').Split('\n')
                )
                {
                    text.Append(indent).Append("> ").Append(line).Append('\n');
                }

                text.Append('\n');
                break;
            case "codeBlock":
                text.Append(indent).Append("```\n");
                text.Append(indent).Append(Plain(block)).Append('\n');
                text.Append(indent).Append("```\n\n");
                break;
            case "horizontalRule":
                text.Append(indent).Append("---\n\n");
                break;
            case "image":
                text.Append(indent).Append(Image(block)).Append("\n\n");
                break;
            case "youtube":
                string src = block["attrs"]?["src"]?.ToString() ?? string.Empty;
                text.Append(indent)
                    .Append(src.Length == 0 ? Placeholder(type) : $"<{src}>")
                    .Append("\n\n");
                break;
            default:
                text.Append(indent).Append(Placeholder(type)).Append("\n\n");
                break;
        }
    }

    private static void List(
        JsonObject list,
        StringBuilder text,
        string indent,
        bool ordered
    )
    {
        int number = list["attrs"]?["start"]?.GetValue<int>() ?? 1;
        foreach (JsonNode? child in Children(list))
        {
            if (child is not JsonObject item)
            {
                continue;
            }

            string marker = ordered ? $"{number++}. " : "- ";
            if (Type(item) != "listItem")
            {
                text.Append(indent)
                    .Append(marker)
                    .Append(Placeholder(Type(item)))
                    .Append('\n');
                continue;
            }

            StringBuilder inner = new();
            Blocks(item, inner, string.Empty);
            string[] lines = inner.ToString().TrimEnd('\n').Split('\n');
            string pad = new(' ', marker.Length);
            for (int lineIdx = 0; lineIdx < lines.Length; lineIdx++)
            {
                text.Append(indent)
                    .Append(lineIdx == 0 ? marker : pad)
                    .Append(lines[lineIdx])
                    .Append('\n');
            }
        }
    }

    private static string Inline(JsonObject block)
    {
        StringBuilder text = new();
        foreach (JsonNode? child in Children(block))
        {
            if (child is not JsonObject node)
            {
                continue;
            }

            switch (Type(node))
            {
                case "text":
                    text.Append(Marked(node));
                    break;
                case "hardBreak":
                    text.Append("  \n");
                    break;
                case "image":
                    text.Append(Image(node));
                    break;
                default:
                    text.Append(Placeholder(Type(node)));
                    break;
            }
        }

        return text.ToString();
    }

    private static string Marked(JsonObject node)
    {
        string value = Escape(node["text"]?.ToString() ?? string.Empty);
        foreach (JsonNode? markNode in Children(node, "marks"))
        {
            if (markNode is not JsonObject mark)
            {
                continue;
            }

            string type = Type(mark);
            value = type switch
            {
                "bold" => $"**{value}**",
                "italic" => $"*{value}*",
                "strike" => $"~~{value}~~",
                "code" => $"`{node["text"]}`",
                "link" => $"[{value}]({mark["attrs"]?["href"]})",
                _ => $"{value}{Placeholder($"{type} mark")}",
            };
        }

        return value;
    }

    private static string Image(JsonObject node)
    {
        string alt = node["attrs"]?["alt"]?.ToString() ?? string.Empty;
        string? mediaId = node["attrs"]?["mediaId"]?.ToString();
        return mediaId is null
            ? Placeholder("image")
            : $"![{alt}](media:{mediaId})";
    }

    private static string Plain(JsonObject block) =>
        string.Concat(
            Children(block)
                .OfType<JsonObject>()
                .Select(node => node["text"]?.ToString() ?? string.Empty)
        );

    private static string Placeholder(string type) => $"[unsupported: {type}]";

    private static string Type(JsonObject node) =>
        node["type"]?.ToString() ?? "(no type)";

    private static IEnumerable<JsonNode?> Children(
        JsonObject node,
        string property = "content"
    ) => node[property] is JsonArray array ? array : [];

    // Characters that would turn plain text into Markdown.
    private static string Escape(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("*", "\\*", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal);
}
