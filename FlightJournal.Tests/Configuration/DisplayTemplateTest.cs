using System;
using System.CodeDom.Compiler;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web;
using System.Web.Mvc;
using System.Web.Mvc.Razor;
using System.Web.Razor;
using System.Web.Routing;
using System.Web.WebPages;
using FakeItEasy;
using FlightJournal.Web.Models;
using Microsoft.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Configuration
{
    /// <summary>
    /// Flight notes and airfields are shown exactly as typed. Renders the real display templates, without a web server.
    /// </summary>
    [TestClass]
    public class DisplayTemplateTest
    {
        private static readonly Dictionary<string, Type> Compiled = new Dictionary<string, Type>();

        private static string TemplateFolder => Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "FlightJournal.Web", "Views", "Shared", "DisplayTemplates"));

        [TestMethod]
        public void Short_note_is_shown_as_typed()
        {
            const string note = "<b>Øvelse</b> & 'let' \"vind\" på Åsen";
            Assert.IsTrue(note.Length <= 40);

            var html = Render("Description", note);

            AssertNoMarkup(html);
            Assert.AreEqual(note, HttpUtility.HtmlDecode(html));
        }

        [TestMethod]
        public void Note_of_40_characters_is_not_shortened()
        {
            var note = new string('a', 40);
            Assert.AreEqual(note, Render("Description", note));
        }

        [TestMethod]
        public void Long_note_shows_37_characters_and_the_rest_in_the_title()
        {
            var note = new string('a', 37) + "bcde";
            Assert.AreEqual(new string('a', 37) + " <span title=\"[...]bcde\">[...]</span>", Render("Description", note));
        }

        [TestMethod]
        public void Long_note_is_shown_as_typed_in_the_text_and_in_the_title()
        {
            const string first = "<b>Æble</b> & \"skum\" 'på' vej til Åsen";
            var note = first.Substring(0, 37) + "\" class=\"x\" 'y' <i>Ø</i> & slut";

            var html = Render("Description", note);

            var parts = Regex.Match(html, "^(?<text>[^<>]*) <span title=\"(?<title>[^\"<>]*)\">\\[\\.\\.\\.\\]</span>$");
            Assert.IsTrue(parts.Success, html);
            Assert.AreEqual(note.Substring(0, 37), HttpUtility.HtmlDecode(parts.Groups["text"].Value));
            Assert.AreEqual("[...]" + note.Substring(37), HttpUtility.HtmlDecode(parts.Groups["title"].Value));
        }

        [TestMethod]
        public void Line_breaks_and_ampersands_in_a_note_are_kept()
        {
            const string note = "Tur & retur\r\nÆ Ø Å";
            var html = Render("Description", note);

            StringAssert.Contains(html, "Tur &amp; retur\r\n");
            Assert.AreEqual(note, HttpUtility.HtmlDecode(html));
        }

        [TestMethod]
        public void Empty_note_shows_nothing()
        {
            Assert.AreEqual("", Render<string>("Description", null));
            Assert.AreEqual("", Render("Description", ""));
        }

        [TestMethod]
        public void Airfield_is_shown_as_typed()
        {
            var airfield = new Location { Name = "<b>Åsen</b> & \"Øst\" 'mark'", ICAO = "EK<i>", Country = "DK" };

            var html = Render("Location", airfield);

            AssertNoMarkup(html);
            Assert.AreEqual(airfield.ToString(), HttpUtility.HtmlDecode(html));
        }

        [TestMethod]
        public void Missing_airfield_shows_nothing()
        {
            Assert.AreEqual("", Render<Location>("Location", null));
        }

        [TestMethod]
        public void Display_templates_do_not_write_raw_output()
        {
            var files = Directory.GetFiles(TemplateFolder)
                .Where(f => f.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".ascx", StringComparison.OrdinalIgnoreCase))
                .ToList();
            Assert.IsTrue(files.Count > 0, "No templates found");

            // <%= writes as is, unless the value goes through Html.Encode.
            const string raw = @"Response\.Write|Html\.Raw|HtmlString|WriteLiteral|Output\.Write|<%=(?!\s*(\(Model\s*!=\s*null\)\s*\?\s*)?Html\.Encode\()";
            var hits = files.Where(f => Regex.IsMatch(File.ReadAllText(f), raw)).Select(Path.GetFileName).ToList();
            Assert.AreEqual(0, hits.Count, string.Join(Environment.NewLine, hits));
        }

        [TestMethod]
        public void Each_display_template_exists_once()
        {
            // With the same name twice, the .ascx file would be used instead of the .cshtml file.
            var names = Directory.GetFiles(TemplateFolder).Select(Path.GetFileNameWithoutExtension)
                .GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.AreEqual(0, names.Count, string.Join(Environment.NewLine, names));
        }

        private static void AssertNoMarkup(string html)
        {
            Assert.IsFalse(html.Contains("<") || html.Contains(">") || html.Contains("\""), html);
        }

        /// <summary>Compiles the template with the Razor host that MVC uses, and returns the output without the whitespace around it.</summary>
        private static string Render<T>(string template, T model) where T : class
        {
            var page = (WebViewPage<T>)Activator.CreateInstance(Compile(template));
            var http = A.Fake<HttpContextBase>();
            A.CallTo(() => http.Items).Returns(new Hashtable());
            var controller = new ControllerContext(http, new RouteData(), A.Fake<ControllerBase>());
            using (var writer = new StringWriter())
            {
                var viewData = new ViewDataDictionary<T>(model);
                page.VirtualPath = "~/Views/Shared/DisplayTemplates/" + template + ".cshtml";
                page.ViewData = viewData;
                page.ViewContext = new ViewContext(controller, A.Fake<IView>(), viewData, new TempDataDictionary(), writer);
                page.InitHelpers();
                page.ExecutePageHierarchy(new WebPageContext(http, null, null), writer, null);
                return writer.ToString().Trim();
            }
        }

        private static Type Compile(string template)
        {
            lock (Compiled)
            {
                if (Compiled.TryGetValue(template, out var known))
                    return known;

                var file = Path.Combine(TemplateFolder, template + ".cshtml");
                Assert.IsTrue(File.Exists(file), "Template not found: " + template + ".cshtml");
                var host = new MvcWebPageRazorHost("~/Views/Shared/DisplayTemplates/" + template + ".cshtml", file)
                {
                    DefaultBaseClass = "FlightJournal.Web.Translations.LocalizedWebViewPage" // as in Views/web.config
                };
                GeneratorResults generated;
                using (var reader = new StreamReader(file))
                    generated = new RazorTemplateEngine(host).GenerateCode(reader);
                Assert.IsTrue(generated.Success, string.Join(Environment.NewLine, generated.ParserErrors.Select(e => e.Message)));

                var references = AppDomain.CurrentDomain.GetAssemblies()
                    .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
                    .GroupBy(a => a.GetName().Name)
                    .Select(g => g.First().Location)
                    .Where(l => !l.EndsWith("mscorlib.dll", StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                using (var compiler = new CSharpCodeProvider())
                {
                    var result = compiler.CompileAssemblyFromDom(new CompilerParameters(references) { GenerateInMemory = true }, generated.GeneratedCode);
                    Assert.IsFalse(result.Errors.HasErrors, string.Join(Environment.NewLine, result.Errors.Cast<CompilerError>()));
                    return Compiled[template] = result.CompiledAssembly.GetTypes().Single(t => typeof(WebViewPage).IsAssignableFrom(t));
                }
            }
        }
    }
}
