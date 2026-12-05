
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LR4_Reflection_V14
{
    public partial class MainWindow : Window
    {
        private List<Vector3> points = new();
        private List<int> triangles = new();
        private JsonElement settings;
        private bool ready = false;

        public MainWindow()
        {
            InitializeComponent();
            Loaded += Window_Loaded;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                string folder = AppContext.BaseDirectory;

                using JsonDocument document = JsonDocument.Parse(
                    File.ReadAllText(Path.Combine(folder, "config.json")));

                settings = document.RootElement.Clone();

                string fileName = settings.GetProperty("input")
                    .GetProperty("file_name").GetString() ?? "";

                double[,] depth = ReadDepthMap(
                    Path.Combine(folder, fileName));

                (points, triangles) = BuildMesh(depth);

                string model = settings.GetProperty("reflection_model")
                    .GetProperty("type").GetString() ?? "lambert";

                ModelCombo.SelectedIndex = model switch
                {
                    "blinn-phong" => 1,
                    "torrance-sparrow" => 2,
                    _ => 0
                };

                ready = true;
                RenderImage();

                MessageBox.Show(
                    $"Карта: {depth.GetLength(1)} × {depth.GetLength(0)}\n" +
                    $"Точек поверхности: {points.Count}\n" +
                    $"Треугольников: {triangles.Count / 3}",
                    "Чтение карты глубины");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Ошибка: " + ex.Message);
            }
        }

        private static double[,] ReadDepthMap(string path)
        {
            using BinaryReader reader =
                new BinaryReader(File.OpenRead(path));

            if (reader.BaseStream.Length !=
                16L + 480L * 640 * sizeof(double))
                throw new Exception("Неверный размер файла.");

            double height = reader.ReadDouble();
            double width = reader.ReadDouble();

            if (height != 480 || width != 640)
                throw new Exception("Неверные размеры карты.");

            double[,] depth = new double[480, 640];

            for (int y = 0; y < 480; y++)
            {
                for (int x = 0; x < 640; x++)
                {
                    double value = reader.ReadDouble();

                    if (!double.IsFinite(value))
                        throw new Exception("Некорректное значение глубины.");

                    depth[y, x] = value;
                }
            }

            return depth;
        }

        private static (List<Vector3>, List<int>) BuildMesh(
            double[,] depth)
        {
            int height = depth.GetLength(0);
            int width = depth.GetLength(1);

            List<Vector3> points = new();
            List<int> triangles = new();
            int[,] ids = new int[height, width];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    ids[y, x] = -1;

                    if (depth[y, x] == 0)
                        continue;

                    ids[y, x] = points.Count;

                    points.Add(new Vector3(
                        x,
                        height - 1 - y,
                        (float)(depth[y, x] * 0.1)));
                }
            }

            // Соединение соседних точек карты треугольниками
            for (int y = 0; y < height - 1; y++)
            {
                for (int x = 0; x < width - 1; x++)
                {
                    int a = ids[y, x];
                    int b = ids[y, x + 1];
                    int c = ids[y + 1, x];
                    int d = ids[y + 1, x + 1];

                    int count = (a >= 0 ? 1 : 0) +
                                (b >= 0 ? 1 : 0) +
                                (c >= 0 ? 1 : 0) +
                                (d >= 0 ? 1 : 0);

                    if (count == 3)
                    {
                        if (a < 0) Add(b, d, c);
                        else if (b < 0) Add(a, d, c);
                        else if (c < 0) Add(a, b, d);
                        else Add(a, b, c);
                    }
                    else if (count == 4)
                    {
                        if (Math.Abs(depth[y, x] -
                                     depth[y + 1, x + 1]) <
                            Math.Abs(depth[y, x + 1] -
                                     depth[y + 1, x]))
                        {
                            Add(a, b, d);
                            Add(a, d, c);
                        }
                        else
                        {
                            Add(a, b, c);
                            Add(b, d, c);
                        }
                    }
                }
            }

            return (points, triangles);

            void Add(int a, int b, int c)
            {
                triangles.Add(a);
                triangles.Add(c);
                triangles.Add(b);
            }
        }

        private static Vector3 ReadVector(JsonElement array)
        {
            return new Vector3(
                array[0].GetSingle(),
                array[1].GetSingle(),
                array[2].GetSingle());
        }

        private void ModelCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (ready)
                RenderImage();
        }

        private (float Diffuse, float Specular) CalculateLight(
            Vector3 normal, Vector3 view, Vector3 light, int model)
        {
            JsonElement reflection =
                settings.GetProperty("reflection_model");

            float ambient = reflection.GetProperty("ambient").GetSingle();
            float diffuse = reflection.GetProperty("diffuse").GetSingle();
            float specular = reflection.GetProperty("specular").GetSingle();
            float shininess = reflection.GetProperty("shininess").GetSingle();
            float roughness = Math.Clamp(
                reflection.GetProperty("roughness").GetSingle(),
                0.05f, 1f);

            float intensity = settings.GetProperty("light")
                .GetProperty("intensity").GetSingle();

            float nl = Math.Max(0, Vector3.Dot(normal, light));
            float brightness = ambient + diffuse * nl * intensity;

            if (model == 0 || nl <= 0)
                return (brightness, 0);

            Vector3 sum = light + view;

            if (sum.LengthSquared() < 0.000001f)
                return (brightness, 0);

            Vector3 half = Vector3.Normalize(sum);

            float nh = Math.Max(0, Vector3.Dot(normal, half));

            if (model == 1)
            {
                float highlight = specular *
                    MathF.Pow(nh, Math.Max(1, shininess)) *
                    intensity;

                return (brightness, highlight);
            }

            // Микрофасетная модель Кука-Торренса
            float nv = Math.Max(0.001f, Vector3.Dot(normal, view));
            float vh = Math.Clamp(Vector3.Dot(view, half), 0, 1);

            float a = roughness * roughness;
            float a2 = a * a;

            float d = nh * nh * (a2 - 1) + 1;
            float distribution = a2 / (MathF.PI * d * d);

            float k = MathF.Pow(roughness + 1, 2) / 8;
            float g1 = nv / (nv * (1 - k) + k);
            float g2 = nl / (nl * (1 - k) + k);

            float fresnel = specular +
                (1 - specular) * MathF.Pow(1 - vh, 5);

            float highlight2 =
                distribution * g1 * g2 * fresnel /
                Math.Max(0.001f, 4 * nv * nl);

            return (brightness, highlight2 * nl * intensity);
        }

        private void RenderImage()
        {
            JsonElement render = settings.GetProperty("render");
            JsonElement camera = settings.GetProperty("camera");
            JsonElement light = settings.GetProperty("light");

            int width = render.GetProperty("width").GetInt32();
            int height = render.GetProperty("height").GetInt32();

            if (width <= 0 || height <= 0)
                throw new Exception("Неверный размер изображения.");

            Vector3 eye = ReadVector(camera.GetProperty("position"));
            Vector3 target = ReadVector(camera.GetProperty("target"));

            Vector3 lightDir = Vector3.Normalize(
                ReadVector(light.GetProperty("direction")));

            Vector3 forward = Vector3.Normalize(target - eye);
            Vector3 right = Vector3.Normalize(
                Vector3.Cross(forward, Vector3.UnitZ));
            Vector3 up = Vector3.Cross(right, forward);

            float focal = (float)(
                height / (2 * Math.Tan(Math.PI / 6)));

            var projected =
                new (float X, float Y, float Z)[points.Count];

            for (int i = 0; i < points.Count; i++)
            {
                Vector3 p = points[i] - eye;
                float z = Vector3.Dot(p, forward);

                if (z <= 0.01f)
                {
                    projected[i] = (float.NaN, float.NaN, z);
                    continue;
                }

                projected[i] = (
                    width / 2f + Vector3.Dot(p, right) * focal / z,
                    height / 2f - Vector3.Dot(p, up) * focal / z,
                    z
                );
            }

            byte[] pixels = new byte[width * height * 4];
            float[] zBuffer = new float[width * height];

            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = 42;
                pixels[i + 1] = 29;
                pixels[i + 2] = 23;
                pixels[i + 3] = 255;
            }

            int model = ModelCombo.SelectedIndex;
            float minZ = -62.07145f;
            float maxZ = 445.782f;

            for (int i = 0; i < triangles.Count; i += 3)
            {
                int ia = triangles[i];
                int ib = triangles[i + 1];
                int ic = triangles[i + 2];

                Vector3 a = points[ia];
                Vector3 b = points[ib];
                Vector3 c = points[ic];

                Vector3 normal = Vector3.Cross(b - a, c - a);

                if (normal.LengthSquared() < 0.000001f)
                    continue;

                normal = Vector3.Normalize(normal);

                Vector3 center = (a + b + c) / 3f;
                Vector3 viewDir = Vector3.Normalize(eye - center);

                var (brightness, highlight) =
                    CalculateLight(normal, viewDir, lightDir, model);

                float t = Math.Clamp(
                    ((a.Z + b.Z + c.Z) / 3f - minZ) /
                    (maxZ - minZ), 0f, 1f);

                byte red = (byte)Math.Clamp(
                    (45 + 170 * t) * brightness + 255 * highlight,
                    0f, 255f);

                byte green = (byte)Math.Clamp(
                    (125 + 55 * t) * brightness + 255 * highlight,
                    0f, 255f);

                byte blue = (byte)Math.Clamp(
                    (205 - 100 * t) * brightness + 255 * highlight,
                    0f, 255f);

                var p0 = projected[ia];
                var p1 = projected[ib];
                var p2 = projected[ic];

                if (p0.Z <= 0.01f ||
                    p1.Z <= 0.01f ||
                    p2.Z <= 0.01f)
                    continue;

                float area =
                    (p1.X - p0.X) * (p2.Y - p0.Y) -
                    (p1.Y - p0.Y) * (p2.X - p0.X);

                if (!float.IsFinite(area) ||
                    Math.Abs(area) < 0.000001f)
                    continue;

                int minX = Math.Max(0, (int)Math.Floor(
                    Math.Min(p0.X, Math.Min(p1.X, p2.X))));

                int maxX = Math.Min(width - 1, (int)Math.Ceiling(
                    Math.Max(p0.X, Math.Max(p1.X, p2.X))));

                int minY = Math.Max(0, (int)Math.Floor(
                    Math.Min(p0.Y, Math.Min(p1.Y, p2.Y))));

                int maxY = Math.Min(height - 1, (int)Math.Ceiling(
                    Math.Max(p0.Y, Math.Max(p1.Y, p2.Y))));

                for (int y = minY; y <= maxY; y++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        float px = x + 0.5f;
                        float py = y + 0.5f;

                        float w0 = (
                            (p1.X - px) * (p2.Y - py) -
                            (p1.Y - py) * (p2.X - px)) / area;

                        float w1 = (
                            (p2.X - px) * (p0.Y - py) -
                            (p2.Y - py) * (p0.X - px)) / area;

                        float w2 = 1 - w0 - w1;

                        if (w0 < 0 || w1 < 0 || w2 < 0)
                            continue;

                        float depth =
                            w0 / p0.Z + w1 / p1.Z + w2 / p2.Z;

                        int index = y * width + x;

                        if (depth <= zBuffer[index])
                            continue;

                        zBuffer[index] = depth;

                        int k = index * 4;

                        pixels[k] = blue;
                        pixels[k + 1] = green;
                        pixels[k + 2] = red;
                        pixels[k + 3] = 255;
                    }
                }
            }

            WriteableBitmap bitmap = new WriteableBitmap(
                width, height, 96, 96,
                PixelFormats.Bgra32, null);

            bitmap.WritePixels(
                new Int32Rect(0, 0, width, height),
                pixels, width * 4, 0);

            RenderCanvas.Width = width;
            RenderCanvas.Height = height;
            ResultImage.Width = width;
            ResultImage.Height = height;
            ResultImage.Source = bitmap;

            string name = model switch
            {
                1 => "Фонга-Блинна",
                2 => "Торренса-Сперроу",
                _ => "Ламберта"
            };

            Title = "ЛР 4 — Модель " + name;
            StatusText.Text = "Вариант 14 | C# | Canvas | " + name;
        }
    }
}
