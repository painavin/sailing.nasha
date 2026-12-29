/*
 * Module Name
 *
 *      McpToolAccess.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md section 7
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      Each connector tool declares the area it belongs to and the lowest
 *      site role that may use it. The caller, and the gate that hides a tool
 *      from a caller who may not use it, are in McpToolGate.cs.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using NashaLib.Common;

namespace NashaApi.Mcp;

// Put on every tool method; a tool without it is never listed or run.
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class McpToolAccessAttribute(string area, Role minimumRole)
    : Attribute
{
    public string Area { get; } = area;

    // Public lets any signed-in person in; the rest follow RoleRules.
    public Role MinimumRole { get; } = minimumRole;
}

// The areas a tool may name; each has its role list in security.md.
public static class McpToolAreas
{
    public const string Connector = "connector";
}
