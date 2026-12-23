// Lê gravadores de uma planilha .xlsx. As colunas são achadas pelo título, em qualquer ordem.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace PrimeCameras
{
    public static class Spreadsheet
    {
        static readonly XNamespace N = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        // problems recebe as linhas deixadas de fora. Nunca inclui a senha.
        public static List<Device> ReadDevices(string file, List<string> problems)
        {
            var rows = Rows(file);
            int head = rows.FindIndex(r => r.Values.Any(v => Key(v) == "nome") && r.Values.Any(v => Key(v) == "senha"));
            if (head < 0) throw new InvalidDataException("A planilha precisa ter uma linha de títulos com Nome e Senha.");
            var cols = new Dictionary<string, int>();
            foreach (var c in rows[head]) if (!cols.ContainsKey(Key(c.Value))) cols[Key(c.Value)] = c.Key;

            var list = new List<Device>();
            for (int i = head + 1; i < rows.Count; i++)
            {
                var row = rows[i];
                Func<string, string> get = k => { int c; string v; return cols.TryGetValue(k, out c) && row.TryGetValue(c, out v) ? v : ""; };
                if (row.Values.All(string.IsNullOrWhiteSpace)) continue;
                var d = new Device { Name = get("nome").Trim(), Host = get("ip").Trim(), Serial = get("idcloud").Trim().ToUpperInvariant() };
                var way = Key(get("conexao"));
                d.Cloud = way == "" ? d.Serial != "" : way.Contains("cloud");
                d.Compat = Key(get("compatibilidade")) == "sim";
                if (get("usuario").Trim() != "") d.User = get("usuario").Trim();
                string where = "Linha " + (d.Name != "" ? "de " + d.Name : (i + 1).ToString()) + ": ", port = get("porta").Trim();
                int number = 37777;
                if (port != "" && (!int.TryParse(port, out number) || number < 1 || number > 65535)) { problems.Add(where + "porta inválida"); continue; }
                d.Port = number;
                if (d.Cloud ? d.Serial == "" : d.Host == "") { problems.Add(where + (d.Cloud ? "falta o ID (Cloud)" : "falta o IP")); continue; }
                if (get("senha") == "") { problems.Add(where + "falta a senha"); continue; }
                d.Password = get("senha");
                if (d.Name == "") d.Name = d.Host != "" ? d.Host : d.Serial;
                list.Add(d);
            }
            return list;
        }

        // "ID (Cloud)" e "id cloud" viram "idcloud".
        static string Key(string s)
        {
            return new string((s ?? "").Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c)).ToArray()).ToLowerInvariant();
        }

        // Linhas da primeira aba: número da coluna -> texto.
        static List<Dictionary<int, string>> Rows(string file)
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) // pode estar aberta no Excel
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var id = (string)Part(zip, "xl/workbook.xml").Descendants(N + "sheet").First().Attribute(R + "id");
                var target = (string)Part(zip, "xl/_rels/workbook.xml.rels").Root.Elements().First(e => (string)e.Attribute("Id") == id).Attribute("Target");
                var sheet = Part(zip, target.StartsWith("/") ? target.Substring(1) : "xl/" + target);
                var shared = zip.GetEntry("xl/sharedStrings.xml") == null ? new List<string>() : Part(zip, "xl/sharedStrings.xml").Root.Elements(N + "si").Select(Rich).ToList();
                return sheet.Descendants(N + "row").Select(r =>
                {
                    var cells = new Dictionary<int, string>();
                    int next = 0;
                    foreach (var c in r.Elements(N + "c"))
                    {
                        var at = (string)c.Attribute("r");
                        int col = at == null ? next : at.TakeWhile(char.IsLetter).Aggregate(0, (n, ch) => n * 26 + ch - 'A' + 1) - 1;
                        next = col + 1;
                        var type = (string)c.Attribute("t");
                        var value = (string)c.Element(N + "v") ?? "";
                        cells[col] = type == "s" ? shared[int.Parse(value)] : type == "inlineStr" ? Rich(c.Element(N + "is")) : value;
                    }
                    return cells;
                }).ToList();
            }
        }
        static XDocument Part(ZipArchive zip, string name)
        {
            var entry = zip.GetEntry(name);
            if (entry == null) throw new InvalidDataException("O arquivo não é uma planilha do Excel (.xlsx).");
            using (var s = entry.Open()) return XDocument.Load(s, LoadOptions.PreserveWhitespace);
        }
        // Texto com partes formatadas (<r>) ou simples (<t>), sem a pronúncia (<rPh>).
        static string Rich(XElement e) { return e == null ? "" : string.Concat(e.Descendants(N + "t").Where(t => t.Parent.Name != N + "rPh").Select(t => t.Value)); }
    }
}
