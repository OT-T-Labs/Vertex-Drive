// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// Marks a static method as a tool for the OTT Labs MCP (de.ott-labs.ottlabs-mcp 1.14+): project/list indexes every
// method carrying an attribute NAMED McpTool, in any assembly, and shows its Description; project/call runs it as
// "VertexDriveAPI.Method" with args or kwargs. The MCP matches the attribute by name, so this package needs no
// reference to the MCP package, and the attribute is harmless without it.

using System;

namespace OTTLabs.VertexDrive
{
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class McpToolAttribute : Attribute
    {
        public string Description { get; }
        public McpToolAttribute(string description = null) { Description = description; }
    }
}
