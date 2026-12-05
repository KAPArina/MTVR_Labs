
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Windows;
using System.Xml;

namespace LR4_Reflection_V14
{
    public partial class MainWindow
    {
        private void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (points.Count == 0)
                    throw new Exception("Модель ещё не загружена.");

                var output = settings.GetProperty("output");

                string format = (output.GetProperty("format")
                    .GetString() ?? "").ToLowerInvariant();

                string fileName = output.GetProperty("file_name")
                    .GetString() ?? "";

                if (format != "amf" && format != "obj" && format != "stl")
                    throw new Exception("Неизвестный формат экспорта.");

                if (string.IsNullOrWhiteSpace(fileName))
                    throw new Exception("Не указано имя выходного файла.");

                string path = Path.IsPathRooted(fileName)
                    ? fileName
                    : Path.Combine(AppContext.BaseDirectory, fileName);

                path = Path.ChangeExtension(path, "." + format);

                var (vertices, faces) = MakeSolid();

                switch (format)
                {
                    case "amf":
                        SaveAmf(path, vertices, faces);
                        break;

                    case "obj":
                        SaveObj(path, vertices, faces);
                        break;

                    case "stl":
                        SaveStl(path, vertices, faces);
                        break;
                }

                MessageBox.Show(
                    $"Формат: {format.ToUpperInvariant()}\n" +
                    $"Вершин: {vertices.Count}\n" +
                    $"Треугольников: {faces.Count / 3}\n\n" +
                    $"Сохранено:\n{path}",
                    "Экспорт завершён");
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Ошибка экспорта: " + ex.Message,
                    "Ошибка");
            }
        }

        private (List<Vector3>, List<int>) MakeSolid()
        {
            int n = points.Count;

            var edges = new Dictionary<
                (int, int), (int From, int To, int Count)>();

            // Определение граничных рёбер поверхности
            for (int i = 0; i < triangles.Count; i += 3)
            {
                int a = triangles[i];
                int b = triangles[i + 1];
                int c = triangles[i + 2];

                AddEdge(a, b);
                AddEdge(b, c);
                AddEdge(c, a);
            }

            if (edges.Values.Any(edge => edge.Count > 2))
                throw new Exception("Некорректные рёбра поверхности.");

            float minZ = points.Min(p => p.Z);
            float maxZ = points.Max(p => p.Z);
            float baseZ = minZ - Math.Max(1f, (maxZ - minZ) * 0.05f);

            var vertices = new List<Vector3>(n * 2);
            var faces = new List<int>(triangles.Count * 2);

            foreach (Vector3 p in points)
                vertices.Add(new Vector3(p.X, p.Y, p.Z - baseZ));

            foreach (Vector3 p in points)
                vertices.Add(new Vector3(p.X, p.Y, 0));

            // Верхняя и нижняя поверхности
            faces.AddRange(triangles);

            for (int i = 0; i < triangles.Count; i += 3)
            {
                int a = triangles[i];
                int b = triangles[i + 1];
                int c = triangles[i + 2];

                faces.Add(c + n);
                faces.Add(b + n);
                faces.Add(a + n);
            }

            // Соединение границ с основанием
            foreach (var edge in edges.Values)
            {
                if (edge.Count != 1)
                    continue;

                int a = edge.From;
                int b = edge.To;

                faces.AddRange(new[]
                {
                    a, a + n, b,
                    b, a + n, b + n
                });
            }

            return (vertices, faces);

            void AddEdge(int a, int b)
            {
                var key = (Math.Min(a, b), Math.Max(a, b));

                if (edges.TryGetValue(key, out var edge))
                    edges[key] = (edge.From, edge.To, edge.Count + 1);
                else
                    edges[key] = (a, b, 1);
            }
        }

        private static void SaveObj(
            string path, List<Vector3> vertices, List<int> faces)
        {
            using var writer = new StreamWriter(
                path, false, new UTF8Encoding(false));

            writer.WriteLine("o DepthMap_14");

            foreach (Vector3 p in vertices)
            {
                writer.WriteLine(FormattableString.Invariant(
                    $"v {p.X:R} {p.Y:R} {p.Z:R}"));
            }

            for (int i = 0; i < faces.Count; i += 3)
            {
                writer.WriteLine(
                    $"f {faces[i] + 1} {faces[i + 1] + 1} {faces[i + 2] + 1}");
            }
        }

        private static void SaveStl(
            string path, List<Vector3> vertices, List<int> faces)
        {
            using var writer = new StreamWriter(
                path, false, new UTF8Encoding(false));

            writer.WriteLine("solid DepthMap_14");

            for (int i = 0; i < faces.Count; i += 3)
            {
                Vector3 a = vertices[faces[i]];
                Vector3 b = vertices[faces[i + 1]];
                Vector3 c = vertices[faces[i + 2]];

                Vector3 normal = Vector3.Cross(b - a, c - a);

                if (normal.LengthSquared() > 0)
                    normal = Vector3.Normalize(normal);

                writer.WriteLine(FormattableString.Invariant(
                    $"  facet normal {normal.X:R} {normal.Y:R} {normal.Z:R}"));

                writer.WriteLine("    outer loop");

                writer.WriteLine(FormattableString.Invariant(
                    $"      vertex {a.X:R} {a.Y:R} {a.Z:R}"));

                writer.WriteLine(FormattableString.Invariant(
                    $"      vertex {b.X:R} {b.Y:R} {b.Z:R}"));

                writer.WriteLine(FormattableString.Invariant(
                    $"      vertex {c.X:R} {c.Y:R} {c.Z:R}"));

                writer.WriteLine("    endloop");
                writer.WriteLine("  endfacet");
            }

            writer.WriteLine("endsolid DepthMap_14");
        }

        private static void SaveAmf(
            string path, List<Vector3> vertices, List<int> faces)
        {
            var options = new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(false),
                Indent = false
            };

            using var xml = XmlWriter.Create(path, options);

            xml.WriteStartDocument();
            xml.WriteStartElement("amf");
            xml.WriteAttributeString("unit", "millimeter");

            xml.WriteStartElement("object");
            xml.WriteAttributeString("id", "0");
            xml.WriteStartElement("mesh");
            xml.WriteStartElement("vertices");

            foreach (Vector3 p in vertices)
            {
                xml.WriteStartElement("vertex");
                xml.WriteStartElement("coordinates");

                xml.WriteElementString("x", XmlConvert.ToString(p.X));
                xml.WriteElementString("y", XmlConvert.ToString(p.Y));
                xml.WriteElementString("z", XmlConvert.ToString(p.Z));

                xml.WriteEndElement();
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
            xml.WriteStartElement("volume");

            for (int i = 0; i < faces.Count; i += 3)
            {
                xml.WriteStartElement("triangle");

                xml.WriteElementString("v1", faces[i].ToString());
                xml.WriteElementString("v2", faces[i + 1].ToString());
                xml.WriteElementString("v3", faces[i + 2].ToString());

                xml.WriteEndElement();
            }

            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndElement();
        }
    }
}
