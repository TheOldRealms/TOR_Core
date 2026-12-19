# XmlContracts

Writes and checks `ModuleData/XmlSchemas/tor_*.xsd`: the contracts of the 13 `tor_custom_xmls`
files that TOR_Core reads with `XmlSerializer`. TOR_Tools reads these XSDs; the game does not.

- `Contracts.cs` — one row per file: the type and root name its reader passes to `XmlSerializer`.
- `Program.cs` — `generate` exports each XSD from `TOR_Core.dll`; `check` fails (exit 1) when an
  XSD is stale, a file breaks its XSD, or the serializer cannot read the file.

Run from the module folder after building: `Tools/XmlContracts/obj/out/XmlContracts.exe check`.
`--dll` picks a build other than the committed one.

**Surprise:** the XSDs are looser than the exporter's output on purpose. `XmlSerializer` keeps
the C# default for a missing attribute and reads child elements in any order, so the generator
drops `use="required"` and element order. What still fails is data the game ignores or reads wrongly.
