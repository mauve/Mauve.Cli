# ADR-020: Structured and inherited XML documentation

## Status

Accepted for structured, inherited and tracked included XML documentation.

## Context

Declarative commands and their properties may implement documented interfaces
or inherit from documented base declarations. Repeating their descriptions
can cause the help text to drift. Custom renderers also need structured
metadata without runtime XML parsing. Include files require a tracked and
physically contained build-time input.

## Decision

- Resolve explicit `cref` references against Roslyn compilation symbols.
  Without `cref`, consider overridden or base declarations before implemented
  interfaces. More specific declarations take precedence over ancestors.
- Merge inherited elements by tag and `name`/`cref` identity. Local elements
  win, and ordered repeated elements from the selected source are preserved.
  Inline inheritance inserts the corresponding element's contents.
- Support XPath `path` selection on inherited documentation. Reject invalid
  paths or selections that do not yield nodes.
- Bound recursion depth, total XML characters and processed nodes. Reject
  cycles, unresolved references, malformed XML and excessive expansion with
  MCLI002. DTDs and external entity resolution remain prohibited.
- Perform resolution only during generation, without runtime XML discovery.
- Represent documentation as immutable, bounded nodes in the runtime package;
  definitions, explicit builders and generated models retain their existing
  description strings and constructor signatures. Generated compatibility
  strings and the structured text renderer use the same flattener.
- Keep handler documentation separate from command documentation. Preserve
  specialized member sections for custom renderers without adding them to
  built-in help. Preserve code block line breaks and relative indentation,
  nested list indentation and deterministic plain-text wrapping.
- Sanitize all structured help data recursively. Retain only HTTP(S), mail or
  relative link targets; suppress documentation for sensitive options and
  positionals. Documentation text, links and examples are inert.
- Enroll local XML files as `AdditionalFiles`. A build task opens each XML input
  relative to the project root without following descendant symlinks or
  reparse points, and provides content-addressed snapshots as additional
  texts. The generator verifies their hashes and reads only those tracked
  texts; a missing, ambiguous or invalid include fails with MCLI002. The build
  host, project and intermediate output directory are trusted and must not be
  writable by untrusted processes.
- Resolve each include relative to its declaring source file, or relative to
  its containing XML file for nested includes. If identical include
  declarations in partial files in different directories cannot be
  distinguished, reject them rather than guess. XPath must select nodes.
- Limit XML files and total expansion to 1 MiB, include/inheritance recursion
  to 32 levels, XML nesting to 64 and processed nodes to 16,384. XPath
  expressions are limited to 1,024 characters. Duplicate enrollment is
  rejected for the affected file.

## Consequences

The generator can reuse compilation-provided documentation while keeping help
examples inert and preserving existing explicit attribute overrides. The
generator itself does not open include paths or access the network. The build
task reads enrolled XML files and stores snapshots under the intermediate
output directory. Snapshot files are owner-only on Unix; Windows inherits the
intermediate directory ACL, which must be suitable for the project data.
Linux execution has been tested; macOS and Windows implementations are
unverified. This boundary governs the generator and its task, not independent
compiler XML documentation emission, which may process includes separately.
The runtime model requires no Roslyn dependency, runtime XML parsing or
reflection.

Affected requirement:
[FEAT-11-006](../Requirements/FEAT-11-Declarative-Api-And-Generation.md#feat-11-006---xml-documentation-metadata).
