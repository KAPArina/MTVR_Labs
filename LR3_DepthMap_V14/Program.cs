
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;

class Program
{
    const double PixelStep = 1;
    const double DepthScale = 0.1;

    static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        try
        {
            string path = args.FirstOrDefault(a => a != "--check") ?? "";

            if (path == "")
            {
                Console.Write("Путь к файлу: ");
                path = (Console.ReadLine() ?? "").Trim().Trim('"');

                if (path == "")
                    path = Path.Combine(
                        AppContext.BaseDirectory, "DepthMap_14.dat");
            }

            path = Path.GetFullPath(path);

            double[,] depth = ReadDepthMap(path);
            Mesh mesh = BuildMesh(depth);
            string output = Path.ChangeExtension(path, ".amf");

            Console.WriteLine(
                $"Карта: {depth.GetLength(1)} x {depth.GetLength(0)}");
            Console.WriteLine(
                $"Поверхность: {mesh.Points.Count} вершин, " +
                $"{mesh.Triangles.Count / 3} треугольников");

            ExportAmf(mesh, output);

            if (args.Contains("--check"))
                return 0;

            Console.WriteLine(
                "ЛКМ - вращение, ПКМ - перемещение, колесо - масштаб");
            Console.WriteLine(
                "W - сетка, R - сброс, E - экспорт AMF, Esc - выход");

            var settings = new NativeWindowSettings
            {
                ClientSize = new Vector2i(1100, 760),
                Title = "DepthMap_14 - OpenGL",
                APIVersion = new Version(3, 3),
                Profile = ContextProfile.Core,
                NumberOfSamples = 4
            };

            using var window = new ModelWindow(settings, mesh, output);
            window.Run();

            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("Ошибка: " + ex.Message);
            return 1;
        }
    }

    internal static double[,] ReadDepthMap(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));

        if (reader.BaseStream.Length != 16L + 640L * 480 * sizeof(double))
            throw new InvalidDataException("Неверная длина файла.");

        double height = reader.ReadDouble();
        double width = reader.ReadDouble();

        if (height != 480 || width != 640)
            throw new InvalidDataException("Неверные размеры карты.");

        var depth = new double[480, 640];

        for (int y = 0; y < 480; y++)
        {
            for (int x = 0; x < 640; x++)
            {
                double z = reader.ReadDouble();

                if (!double.IsFinite(z))
                    throw new InvalidDataException(
                        $"Некорректная глубина [{y}, {x}].");

                depth[y, x] = z;
            }
        }

        return depth;
    }

    internal static Mesh BuildMesh(double[,] depth)
    {
        int h = depth.GetLength(0);
        int w = depth.GetLength(1);

        var mesh = new Mesh();
        var ids = new int[h, w];

        // Создание вершин
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                double z = depth[y, x];

                if (!double.IsFinite(z))
                    throw new InvalidDataException("Некорректная глубина.");

                ids[y, x] = -1;

                if (z == 0)
                    continue;

                ids[y, x] = mesh.Points.Count;

                mesh.Points.Add(new Vector3d(
                    x * PixelStep,
                    (h - 1 - y) * PixelStep,
                    z * DepthScale));
            }
        }

        // Построение треугольников
        for (int y = 0; y < h - 1; y++)
        {
            for (int x = 0; x < w - 1; x++)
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
                    if (Math.Abs(depth[y, x] - depth[y + 1, x + 1]) <
                        Math.Abs(depth[y, x + 1] - depth[y + 1, x]))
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

        if (mesh.Triangles.Count == 0)
            throw new InvalidDataException("Нет поверхности.");

        if (mesh.Triangles.Distinct().Count() != mesh.Points.Count)
            throw new InvalidDataException(
                "Обнаружены изолированные вершины.");

        return mesh;

        void Add(int a, int b, int c)
        {
            mesh.Triangles.Add(a);
            mesh.Triangles.Add(c);
            mesh.Triangles.Add(b);
        }
    }

    internal static Mesh MakeSolid(Mesh surface)
    {
        var edges = GetEdges(surface);
        var boundary = edges.Values
            .Where(e => e.Count == 1).ToArray();

        var degree = new int[surface.Points.Count];

        foreach (var e in boundary)
        {
            degree[e.From]++;
            degree[e.To]++;
        }

        if (degree.Any(n => n != 0 && n != 2))
            throw new InvalidDataException(
                "Некорректная граница поверхности.");

        double minZ = surface.Points.Min(p => p.Z);
        double maxZ = surface.Points.Max(p => p.Z);
        double baseZ = minZ - Math.Max(1, (maxZ - minZ) * 0.05);

        int n = surface.Points.Count;
        var solid = new Mesh();

        solid.Points.AddRange(surface.Points.Select(
            p => new Vector3d(p.X, p.Y, p.Z - baseZ)));

        solid.Points.AddRange(surface.Points.Select(
            p => new Vector3d(p.X, p.Y, 0)));

        solid.Triangles.AddRange(surface.Triangles);

        // Основание и боковые грани
        for (int i = 0; i < surface.Triangles.Count; i += 3)
        {
            int a = surface.Triangles[i];
            int b = surface.Triangles[i + 1];
            int c = surface.Triangles[i + 2];

            solid.Triangles.AddRange(new[]
            {
                c + n, b + n, a + n
            });
        }

        foreach (var e in boundary)
        {
            int a = e.From;
            int b = e.To;

            solid.Triangles.AddRange(new[]
            {
                a, a + n, b,
                b, a + n, b + n
            });
        }

        if (GetEdges(solid).Values.Any(
            e => e.Count != 2 || e.Balance != 0))
        {
            throw new InvalidDataException(
                "Не удалось замкнуть модель.");
        }

        double volume = 0;
        var origin = solid.Points[0];

        for (int i = 0; i < solid.Triangles.Count; i += 3)
        {
            var a = solid.Points[solid.Triangles[i]] - origin;
            var b = solid.Points[solid.Triangles[i + 1]] - origin;
            var c = solid.Points[solid.Triangles[i + 2]] - origin;

            volume += Vector3d.Dot(
                a, Vector3d.Cross(b, c)) / 6;
        }

        if (!double.IsFinite(volume) || volume <= 0)
            throw new InvalidDataException(
                "Некорректный объём модели.");

        return solid;
    }

    static Dictionary<(int, int), Edge> GetEdges(Mesh mesh)
    {
        var edges = new Dictionary<(int, int), Edge>();

        for (int i = 0; i < mesh.Triangles.Count; i += 3)
        {
            int a = mesh.Triangles[i];
            int b = mesh.Triangles[i + 1];
            int c = mesh.Triangles[i + 2];

            if (a < 0 || b < 0 || c < 0 ||
                a >= mesh.Points.Count ||
                b >= mesh.Points.Count ||
                c >= mesh.Points.Count)
            {
                throw new InvalidDataException(
                    "Неверный индекс вершины.");
            }

            if (Vector3d.Cross(
                mesh.Points[b] - mesh.Points[a],
                mesh.Points[c] - mesh.Points[a]).LengthSquared == 0)
            {
                throw new InvalidDataException(
                    "Вырожденный треугольник.");
            }

            Add(a, b);
            Add(b, c);
            Add(c, a);
        }

        if (edges.Values.Any(
            e => e.Count > 2 ||
            (e.Count == 2 && e.Balance != 0)))
        {
            throw new InvalidDataException(
                "Нарушена связность сетки.");
        }

        return edges;

        void Add(int a, int b)
        {
            var key = (Math.Min(a, b), Math.Max(a, b));
            edges.TryGetValue(key, out var edge);

            if (edge.Count == 0)
            {
                edge.From = a;
                edge.To = b;
            }

            edge.Count++;
            edge.Balance += a < b ? 1 : -1;

            edges[key] = edge;
        }
    }

    internal static void ExportAmf(Mesh surface, string path)
    {
        Mesh solid = MakeSolid(surface);

        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = false
        };

        string temporary = path + ".tmp";

        try
        {
            using (var xml = XmlWriter.Create(temporary, settings))
            {
                xml.WriteStartDocument();
                xml.WriteStartElement("amf");
                xml.WriteAttributeString("unit", "millimeter");
                xml.WriteAttributeString("version", "1.2");

                xml.WriteStartElement("object");
                xml.WriteAttributeString("id", "0");

                xml.WriteStartElement("mesh");
                xml.WriteStartElement("vertices");

                foreach (var p in solid.Points)
                {
                    xml.WriteStartElement("vertex");
                    xml.WriteStartElement("coordinates");

                    xml.WriteElementString(
                        "x", XmlConvert.ToString(p.X));
                    xml.WriteElementString(
                        "y", XmlConvert.ToString(p.Y));
                    xml.WriteElementString(
                        "z", XmlConvert.ToString(p.Z));

                    xml.WriteEndElement();
                    xml.WriteEndElement();
                }

                xml.WriteEndElement();
                xml.WriteStartElement("volume");

                for (int i = 0; i < solid.Triangles.Count; i += 3)
                {
                    xml.WriteStartElement("triangle");

                    xml.WriteElementString(
                        "v1", XmlConvert.ToString(solid.Triangles[i]));
                    xml.WriteElementString(
                        "v2", XmlConvert.ToString(solid.Triangles[i + 1]));
                    xml.WriteElementString(
                        "v3", XmlConvert.ToString(solid.Triangles[i + 2]));

                    xml.WriteEndElement();
                }

                xml.WriteEndElement();
                xml.WriteEndElement();
                xml.WriteEndElement();
                xml.WriteEndElement();
                xml.WriteEndDocument();
            }

            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }

        Console.WriteLine(
            $"AMF: {solid.Points.Count} вершин, " +
            $"{solid.Triangles.Count / 3} треугольников");
        Console.WriteLine("Сохранено: " + path);
    }
}

class Mesh
{
    public List<Vector3d> Points { get; } = new();
    public List<int> Triangles { get; } = new();
}

struct Edge
{
    public int From;
    public int To;
    public int Count;
    public int Balance;
}

class ModelWindow : GameWindow
{
    readonly Mesh mesh;
    readonly string output;

    int vao, vbo, ebo, shader;
    int mvpLocation, modelLocation;

    float yaw = -0.25f;
    float pitch = 0.6f;
    float zoom = 1;

    Vector3 pan;
    bool wireframe;

    const string VertexShader = """
        #version 330 core
        layout(location = 0) in vec3 position;
        layout(location = 1) in vec3 normal;

        uniform mat4 mvp;
        uniform mat4 model;

        out vec3 n;
        out float height;

        void main()
        {
            gl_Position = vec4(position, 1.0) * mvp;
            n = normal * mat3(model);
            height = position.z;
        }
        """;

    const string FragmentShader = """
        #version 330 core
        in vec3 n;
        in float height;

        out vec4 color;

        void main()
        {
            vec3 base = mix(
                vec3(0.12, 0.42, 0.65),
                vec3(0.95, 0.78, 0.40),
                clamp(height + 0.5, 0.0, 1.0));

            float light = 0.3 + 0.7 * abs(dot(
                normalize(n),
                normalize(vec3(0.4, -0.5, 1.0))));

            color = vec4(base * light, 1.0);
        }
        """;

    public ModelWindow(
        NativeWindowSettings settings,
        Mesh data,
        string path)
        : base(new GameWindowSettings
        {
            UpdateFrequency = 60
        }, settings)
    {
        mesh = data;
        output = path;
    }

    protected override void OnLoad()
    {
        base.OnLoad();

        VSync = VSyncMode.On;

        GL.ClearColor(0.07f, 0.09f, 0.13f, 1);
        GL.Enable(EnableCap.DepthTest);
        GL.Enable(EnableCap.Multisample);

        GL.Viewport(
            0, 0, FramebufferSize.X, FramebufferSize.Y);

        shader = CreateProgram();
        mvpLocation = GL.GetUniformLocation(shader, "mvp");
        modelLocation = GL.GetUniformLocation(shader, "model");

        // Центрирование модели для отображения
        var min = new Vector3d(
            mesh.Points.Min(p => p.X),
            mesh.Points.Min(p => p.Y),
            mesh.Points.Min(p => p.Z));

        var max = new Vector3d(
            mesh.Points.Max(p => p.X),
            mesh.Points.Max(p => p.Y),
            mesh.Points.Max(p => p.Z));

        var center = (min + max) / 2;
        double radius = mesh.Points.Max(
            p => (p - center).Length);

        var points = mesh.Points.Select(p => new Vector3(
            (float)((p.X - center.X) / radius),
            (float)((p.Y - center.Y) / radius),
            (float)((p.Z - center.Z) / radius)
        )).ToArray();

        var normals = new Vector3[points.Length];
        int[] indices = mesh.Triangles.ToArray();

        for (int i = 0; i < indices.Length; i += 3)
        {
            int a = indices[i];
            int b = indices[i + 1];
            int c = indices[i + 2];

            var n = Vector3.Cross(
                points[b] - points[a],
                points[c] - points[a]);

            normals[a] += n;
            normals[b] += n;
            normals[c] += n;
        }

        var vertices = new float[points.Length * 6];

        for (int i = 0; i < points.Length; i++)
        {
            var p = points[i];

            var n = normals[i].LengthSquared > 0
                ? normals[i].Normalized()
                : Vector3.UnitZ;

            int j = i * 6;

            vertices[j] = p.X;
            vertices[j + 1] = p.Y;
            vertices[j + 2] = p.Z;

            vertices[j + 3] = n.X;
            vertices[j + 4] = n.Y;
            vertices[j + 5] = n.Z;
        }

        vao = GL.GenVertexArray();
        vbo = GL.GenBuffer();
        ebo = GL.GenBuffer();

        GL.BindVertexArray(vao);

        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);

        GL.BufferData(
            BufferTarget.ArrayBuffer,
            vertices.Length * sizeof(float),
            vertices,
            BufferUsageHint.StaticDraw);

        GL.BindBuffer(BufferTarget.ElementArrayBuffer, ebo);

        GL.BufferData(
            BufferTarget.ElementArrayBuffer,
            indices.Length * sizeof(int),
            indices,
            BufferUsageHint.StaticDraw);

        GL.VertexAttribPointer(
            0, 3, VertexAttribPointerType.Float,
            false, 6 * sizeof(float), 0);

        GL.VertexAttribPointer(
            1, 3, VertexAttribPointerType.Float,
            false, 6 * sizeof(float), 3 * sizeof(float));

        GL.EnableVertexAttribArray(0);
        GL.EnableVertexAttribArray(1);

        GL.BindVertexArray(0);
    }

    float Distance
    {
        get
        {
            float aspect = ClientSize.X /
                (float)Math.Max(1, ClientSize.Y);

            float halfFov = MathF.Atan(
                MathF.Tan(MathF.PI / 8) *
                Math.Min(1, aspect));

            return Math.Max(
                1.05f,
                1.15f / MathF.Sin(halfFov) * zoom);
        }
    }

    protected override void OnRenderFrame(FrameEventArgs e)
    {
        base.OnRenderFrame(e);

        if (FramebufferSize.X <= 0 || FramebufferSize.Y <= 0)
            return;

        GL.Clear(
            ClearBufferMask.ColorBufferBit |
            ClearBufferMask.DepthBufferBit);

        var model =
            Matrix4.CreateRotationZ(yaw) *
            Matrix4.CreateRotationX(pitch);

        var eye = new Vector3(
            0, -1, 0.65f).Normalized() * Distance;

        var view = Matrix4.LookAt(
            eye + pan, pan, Vector3.UnitZ);

        var projection = Matrix4.CreatePerspectiveFieldOfView(
            MathF.PI / 4,
            FramebufferSize.X / (float)FramebufferSize.Y,
            0.01f,
            Math.Max(100, Distance + 10));

        var mvp = model * view * projection;

        GL.UseProgram(shader);
        GL.UniformMatrix4(mvpLocation, true, ref mvp);
        GL.UniformMatrix4(modelLocation, true, ref model);

        GL.PolygonMode(
            TriangleFace.FrontAndBack,
            wireframe ? PolygonMode.Line : PolygonMode.Fill);

        GL.BindVertexArray(vao);

        GL.DrawElements(
            PrimitiveType.Triangles,
            mesh.Triangles.Count,
            DrawElementsType.UnsignedInt,
            0);

        SwapBuffers();
    }

    protected override void OnMouseMove(MouseMoveEventArgs e)
    {
        base.OnMouseMove(e);

        if (!IsFocused)
            return;

        if (MouseState.IsButtonDown(MouseButton.Left))
        {
            yaw += e.DeltaX * 0.008f;

            pitch = Math.Clamp(
                pitch + e.DeltaY * 0.008f,
                -MathF.PI, MathF.PI);
        }
        else if (MouseState.IsButtonDown(MouseButton.Right))
        {
            var forward = new Vector3(
                0, 1, -0.65f).Normalized();

            var right = Vector3.Cross(
                forward, Vector3.UnitZ).Normalized();

            var up = Vector3.Cross(
                right, forward).Normalized();

            float step =
                2 * Distance * MathF.Tan(MathF.PI / 8) /
                Math.Max(1, ClientSize.Y);

            pan += (-right * e.DeltaX + up * e.DeltaY) * step;
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);

        zoom = Math.Clamp(
            zoom * MathF.Exp(-e.OffsetY * 0.12f),
            0.15f, 15);
    }

    protected override void OnKeyDown(KeyboardKeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.IsRepeat)
            return;

        if (e.Key == Keys.W)
            wireframe = !wireframe;

        if (e.Key == Keys.R)
        {
            yaw = -0.25f;
            pitch = 0.6f;
            zoom = 1;
            pan = Vector3.Zero;
            wireframe = false;
        }

        if (e.Key == Keys.Escape)
            Close();

        if (e.Key == Keys.E)
        {
            try
            {
                Program.ExportAmf(mesh, output);
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    "Ошибка экспорта: " + ex.Message);
            }
        }
    }

    protected override void OnFramebufferResize(
        FramebufferResizeEventArgs e)
    {
        base.OnFramebufferResize(e);
        GL.Viewport(0, 0, e.Width, e.Height);
    }

    static int Compile(ShaderType type, string source)
    {
        int id = GL.CreateShader(type);
        GL.ShaderSource(id, source);
        GL.CompileShader(id);

        GL.GetShader(
            id, ShaderParameter.CompileStatus, out int ok);

        if (ok != 0)
            return id;

        string log = GL.GetShaderInfoLog(id);
        GL.DeleteShader(id);

        throw new InvalidOperationException(log);
    }

    static int CreateProgram()
    {
        int vs = 0;
        int fs = 0;
        int program = 0;

        try
        {
            vs = Compile(
                ShaderType.VertexShader, VertexShader);

            fs = Compile(
                ShaderType.FragmentShader, FragmentShader);

            program = GL.CreateProgram();

            GL.AttachShader(program, vs);
            GL.AttachShader(program, fs);
            GL.LinkProgram(program);

            GL.GetProgram(
                program,
                GetProgramParameterName.LinkStatus,
                out int ok);

            if (ok == 0)
                throw new InvalidOperationException(
                    GL.GetProgramInfoLog(program));

            return program;
        }
        catch
        {
            if (program != 0)
                GL.DeleteProgram(program);

            throw;
        }
        finally
        {
            if (vs != 0)
                GL.DeleteShader(vs);

            if (fs != 0)
                GL.DeleteShader(fs);
        }
    }

    protected override void OnUnload()
    {
        GL.DeleteBuffer(vbo);
        GL.DeleteBuffer(ebo);
        GL.DeleteVertexArray(vao);
        GL.DeleteProgram(shader);

        base.OnUnload();
    }
}
