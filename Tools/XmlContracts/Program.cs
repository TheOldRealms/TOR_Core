using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Xml;
using System.Xml.Schema;
using System.Xml.Linq;
using System.Xml.Serialization;

namespace TOR_Core.Tools.XmlContracts
{
    /// <summary>
    /// generate: writes ModuleData/XmlSchemas/&lt;file&gt;.xsd for each row in Contracts.All, from TOR_Core.dll.
    /// check: fails when an XSD is missing or out of date, when a TOR file breaks its XSD,
    /// or when the TOR_Core serializer cannot read the file.
    /// </summary>
    internal static class Program
    {
        private const string SchemaFolder = "ModuleData/XmlSchemas";
        private const int MaxErrorsShown = 15;

        private static int Main(string[] args)
        {
            if (args.Length == 0 || (args[0] != "generate" && args[0] != "check"))
            {
                Console.Error.WriteLine("Usage: XmlContracts generate|check [--module <TOR_Core dir>] [--dll <TOR_Core.dll>] [--game <Bannerlord dir>]");
                return 2;
            }

            var options = Options.Parse(args.Skip(1).ToArray());
            if (options == null)
                return 2;

            AssemblyResolver.Register(options);
            var torCore = Assembly.LoadFrom(options.DllPath);
            Console.WriteLine("TOR_Core.dll: " + options.DllPath);

            return args[0] == "generate" ? Generate(options, torCore) : Check(options, torCore);
        }

        private static int Generate(Options options, Assembly torCore)
        {
            var folder = Path.Combine(options.ModuleDir, SchemaFolder);
            Directory.CreateDirectory(folder);
            foreach (var contract in Contracts.All)
            {
                File.WriteAllText(Path.Combine(folder, contract.SchemaFileName), BuildSchema(contract, ResolveType(torCore, contract)), new UTF8Encoding(false));
                Console.WriteLine("wrote " + SchemaFolder + "/" + contract.SchemaFileName);
            }
            return 0;
        }

        private static int Check(Options options, Assembly torCore)
        {
            var failed = 0;
            foreach (var contract in Contracts.All)
            {
                var type = ResolveType(torCore, contract);
                var problems = new List<string>();

                var schemaPath = Path.Combine(options.ModuleDir, SchemaFolder, contract.SchemaFileName);
                var expected = BuildSchema(contract, type);
                if (!File.Exists(schemaPath))
                    problems.Add("XSD missing: run 'XmlContracts generate'.");
                else if (Normalize(File.ReadAllText(schemaPath)) != Normalize(expected))
                    problems.Add("XSD out of date with TOR_Core.dll: run 'XmlContracts generate'.");

                var xmlPath = Path.Combine(options.ModuleDir, "ModuleData", contract.File);
                if (!File.Exists(xmlPath))
                {
                    problems.Add("XML file missing: ModuleData/" + contract.File);
                }
                else
                {
                    var xsdErrors = ValidateAgainstSchema(xmlPath, expected);
                    if (xsdErrors.Count > 0)
                    {
                        problems.Add(xsdErrors.Count + " XSD error(s):");
                        problems.AddRange(xsdErrors.Take(MaxErrorsShown).Select(e => "  " + e));
                        if (xsdErrors.Count > MaxErrorsShown)
                            problems.Add("  ... " + (xsdErrors.Count - MaxErrorsShown) + " more");
                    }

                    var readError = TryDeserialize(xmlPath, contract, type, out var count);
                    if (readError != null)
                        problems.Add("TOR_Core serializer cannot read it: " + readError);
                    else
                        Console.WriteLine("  serializer reads " + count + " " + (contract.IsList ? "entries" : "object"));
                }

                Console.WriteLine((problems.Count == 0 ? "OK    " : "FAIL  ") + contract.File);
                foreach (var problem in problems)
                    Console.WriteLine("      " + problem);
                if (problems.Count > 0)
                    failed++;
            }

            Console.WriteLine();
            Console.WriteLine(failed == 0
                ? "All " + Contracts.All.Length + " contracts pass."
                : failed + " of " + Contracts.All.Length + " contracts fail.");
            return failed == 0 ? 0 : 1;
        }

        /// <summary>The same type mapping that `new XmlSerializer(type[, new XmlRootAttribute(root)])` uses.</summary>
        private static string BuildSchema(Contract contract, Type type)
        {
            var importer = new XmlReflectionImporter();
            var mapping = contract.Root == null
                ? importer.ImportTypeMapping(type)
                : importer.ImportTypeMapping(type, new XmlRootAttribute(contract.Root));

            var schemas = new XmlSchemas();
            new XmlSchemaExporter(schemas).ExportTypeMapping(mapping);
            if (schemas.Count != 1)
                throw new InvalidOperationException(contract.File + ": expected one schema, got " + schemas.Count + ". The type uses an XML namespace.");

            var exported = new Utf8StringWriter();
            schemas[0].Write(exported);
            var schema = XDocument.Parse(exported.ToString());
            MatchSerializer(schema);
            schema.AddFirst(new XComment(" Generated by Tools/XmlContracts from " + type.FullName + ", read by CSharpSourceCode/" + contract.Reader + ". "
                + "Do not edit by hand: change the class, then run 'XmlContracts generate'. "));

            var writer = new Utf8StringWriter();
            var settings = new XmlWriterSettings { Indent = true, IndentChars = "  ", Encoding = new UTF8Encoding(false) };
            using (var xml = XmlWriter.Create(writer, settings))
                schema.Save(xml);
            return writer.ToString() + Environment.NewLine;
        }

        /// <summary>
        /// XmlSchemaExporter is stricter than XmlSerializer.Deserialize in two ways. This removes both,
        /// so that the XSD fails only the files that the reader would read wrongly:
        /// a missing attribute keeps its C# default, and child elements are read in any order.
        /// </summary>
        private static void MatchSerializer(XDocument schema)
        {
            foreach (var use in schema.Descendants(Xs + "attribute").Attributes("use").Where(a => a.Value == "required").ToList())
                use.Remove();

            foreach (var sequence in schema.Descendants(Xs + "sequence").ToList())
            {
                foreach (var element in sequence.Elements(Xs + "element"))
                {
                    element.SetAttributeValue("minOccurs", null);
                    element.SetAttributeValue("maxOccurs", null);
                }
                sequence.ReplaceWith(new XElement(Xs + "choice",
                    new XAttribute("minOccurs", "0"), new XAttribute("maxOccurs", "unbounded"),
                    sequence.Nodes()));
            }
        }

        private static readonly XNamespace Xs = "http://www.w3.org/2001/XMLSchema";

        private static List<string> ValidateAgainstSchema(string xmlPath, string schemaText)
        {
            var errors = new List<string>();
            var settings = new XmlReaderSettings { ValidationType = ValidationType.Schema };
            settings.ValidationFlags |= XmlSchemaValidationFlags.ReportValidationWarnings;
            using (var schemaReader = XmlReader.Create(new StringReader(schemaText)))
                settings.Schemas.Add(null, schemaReader);
            settings.ValidationEventHandler += (_, e) =>
                errors.Add("line " + e.Exception.LineNumber + ": " + e.Message);

            using (var reader = XmlReader.Create(xmlPath, settings))
            {
                try
                {
                    while (reader.Read()) { }
                }
                catch (XmlException e)
                {
                    errors.Add("line " + e.LineNumber + ": not well-formed: " + e.Message);
                }
            }
            return errors;
        }

        /// <summary>Reads the file the way TOR_Core does. Returns null on success, else the reason.</summary>
        private static string TryDeserialize(string xmlPath, Contract contract, Type type, out int count)
        {
            count = 0;
            try
            {
                var serializer = contract.Root == null ? new XmlSerializer(type) : new XmlSerializer(type, new XmlRootAttribute(contract.Root));
                using (var stream = File.OpenRead(xmlPath))
                {
                    var result = serializer.Deserialize(stream);
                    count = result is System.Collections.ICollection collection ? collection.Count : 1;
                }
                return null;
            }
            catch (Exception e)
            {
                var messages = new List<string>();
                for (var current = e; current != null; current = current.InnerException)
                    messages.Add(current.Message);
                return string.Join(" -> ", messages);
            }
        }

        private static Type ResolveType(Assembly torCore, Contract contract)
        {
            var item = torCore.GetType(contract.TypeName, throwOnError: false);
            if (item == null)
                throw new InvalidOperationException(contract.File + ": type " + contract.TypeName + " is not in TOR_Core.dll. Update Contracts.cs.");
            return contract.IsList ? typeof(List<>).MakeGenericType(item) : item;
        }

        private static string Normalize(string text) => text.Replace("\r\n", "\n").TrimEnd();

        private sealed class Utf8StringWriter : StringWriter
        {
            public override Encoding Encoding => new UTF8Encoding(false);
        }
    }

    internal sealed class Options
    {
        public string ModuleDir { get; private set; }
        public string DllPath { get; private set; }
        public string GameDir { get; private set; }

        /// <summary>Defaults: the module is the current folder, the game is two folders up, the DLL is the committed one.</summary>
        public static Options Parse(string[] args)
        {
            var values = new Dictionary<string, string>();
            for (var i = 0; i < args.Length; i += 2)
            {
                if ((args[i] != "--module" && args[i] != "--dll" && args[i] != "--game") || i + 1 == args.Length)
                {
                    Console.Error.WriteLine("Unknown option or missing value: " + args[i]);
                    return null;
                }
                values[args[i]] = args[i + 1];
            }

            var module = Path.GetFullPath(values.TryGetValue("--module", out var m) ? m : Directory.GetCurrentDirectory());
            if (!File.Exists(Path.Combine(module, "SubModule.xml")))
            {
                Console.Error.WriteLine("Not a module folder (no SubModule.xml): " + module + ". Pass --module.");
                return null;
            }

            var options = new Options
            {
                ModuleDir = module,
                GameDir = Path.GetFullPath(values.TryGetValue("--game", out var g) ? g : Path.Combine(module, "..", "..")),
                DllPath = Path.GetFullPath(values.TryGetValue("--dll", out var d) ? d : Path.Combine(module, "bin", "Win64_Shipping_Client", "TOR_Core.dll")),
            };
            if (!File.Exists(options.DllPath))
            {
                Console.Error.WriteLine("TOR_Core.dll not found: " + options.DllPath + ". Pass --dll.");
                return null;
            }
            if (!Directory.Exists(Path.Combine(options.GameDir, "bin", "Win64_Shipping_Client")))
            {
                Console.Error.WriteLine("Bannerlord not found: " + options.GameDir + ". Pass --game.");
                return null;
            }
            return options;
        }
    }

    /// <summary>Finds the TaleWorlds and TOR dependencies of TOR_Core.dll in the game and module bin folders.</summary>
    internal static class AssemblyResolver
    {
        public static void Register(Options options)
        {
            var folders = new List<string>
            {
                Path.GetDirectoryName(options.DllPath),
                Path.Combine(options.ModuleDir, "bin", "Win64_Shipping_Client"),
                Path.Combine(options.GameDir, "bin", "Win64_Shipping_Client"),
            };
            var modules = Path.Combine(options.GameDir, "Modules");
            if (Directory.Exists(modules))
                folders.AddRange(Directory.GetDirectories(modules).Select(dir => Path.Combine(dir, "bin", "Win64_Shipping_Client")));

            AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
            {
                var file = new AssemblyName(e.Name).Name + ".dll";
                foreach (var folder in folders)
                {
                    var path = Path.Combine(folder, file);
                    if (File.Exists(path))
                        return Assembly.LoadFrom(path);
                }
                return null;
            };
        }
    }
}
