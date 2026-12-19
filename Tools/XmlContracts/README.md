# XmlContracts

Writes and checks `ModuleData/XmlSchemas/tor_*.xsd`: the contracts of the 13 `tor_custom_xmls`
files that TOR_Core reads with `XmlSerializer`. TOR_Tools reads these XSDs; the game does not.

- `Contracts.cs` — one row per file: the type and root name its reader passes to `XmlSerializer`.
- `Program.cs` — `generate` exports each XSD from `TOR_Core.dll`; `check` fails (exit 1) when an
  XSD is stale, a file breaks its XSD, or the serializer cannot read the file.

- `XmlContracts.targets` — imported by both TOR_Core project files. After each build it runs
  `generate`, then `check`; each failing file is a build warning, never an error. Commit a
  changed XSD with the class change. Skip with `-p:XmlContracts=false`. Windows only.

Details of a warning: `Tools/XmlContracts/obj/out/XmlContracts.exe check`, from the module folder.

**Surprise:** the XSDs are looser than the exporter's output on purpose, like `XmlSerializer`:
attributes are optional and child elements come in any order. What fails is data the game
ignores or reads wrongly.
