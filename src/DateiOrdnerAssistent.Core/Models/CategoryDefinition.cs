using System;
using System.Collections.Generic;

namespace DateiOrdnerAssistent.Core.Models;

/// <summary>
/// Definition einer Sortier-Kategorie samt Zielordner und unterstützten Dateiendungen.
/// </summary>
public sealed record CategoryDefinition(
    string Id,
    string Folder,
    string Label,
    string Description,
    IReadOnlySet<string> Extensions);
