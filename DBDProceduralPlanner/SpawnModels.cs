﻿using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;






namespace DBDProceduralPlanner
{
    /*
        * Stand-in models of what spawns at a spawn point, roughly the size and shape of the real thing, so the 3D view shows what stands there
        * and how much room it takes. The real objects are skeletal meshes or editor-only blueprints the planner doesn't draw.
        *
        * Models are built in meters in the spawner's own space, as Unreal sees it: x forward, y right, z up, the spawn point on the ground at
        * the origin. Each kind is built once and kept; the part in the kind's legend color makes it easy to match.
    */
    public static class SpawnModels
    {
        private struct Vertex
        {
            public Vector3 Position;
            public Vector3 Normal;
            public Color Color;
        }


        /* Collects triangles in the current transform; transforms only rotate and move, so normals turn with them unscaled. */
        private sealed class Builder
        {
            private readonly List<Vertex> vertices = new List<Vertex>();
            private readonly Stack<Matrix4x4> saved = new Stack<Matrix4x4>();
            private Matrix4x4 transform = Matrix4x4.Identity;

            public Color Color { get; set; }

            public Vertex[] Vertices
            {
                get { return this.vertices.ToArray(); }
            }


            /* Places what follows: turned by yaw (about z), then pitch (about y) and roll (about x) in degrees, then moved to the position. */
            public void Push(Vector3 position, float yaw, float pitch, float roll)
            {
                this.saved.Push(this.transform);
                Matrix4x4 local = Matrix4x4.CreateRotationX(ToRadians(roll)) * Matrix4x4.CreateRotationY(ToRadians(pitch)) * Matrix4x4.CreateRotationZ(ToRadians(yaw)) * Matrix4x4.CreateTranslation(position);
                this.transform = local * this.transform;
            }


            public void Pop()
            {
                this.transform = this.saved.Pop();
            }


            public void Box(float x, float y, float z, float width, float depth, float height)
            {
                Vector3 half = new Vector3(width, depth, height) / 2f;
                Vector3 center = new Vector3(x, y, z);
                Vector3[] corners = new Vector3[8];
                for (int i = 0; i < 8; i++)
                    corners[i] = center + new Vector3((i & 1) == 0 ? -half.X : half.X, (i & 2) == 0 ? -half.Y : half.Y, (i & 4) == 0 ? -half.Z : half.Z);

                this.Quad(corners[1], corners[3], corners[7], corners[5], Vector3.UnitX);
                this.Quad(corners[2], corners[0], corners[4], corners[6], -Vector3.UnitX);
                this.Quad(corners[3], corners[2], corners[6], corners[7], Vector3.UnitY);
                this.Quad(corners[0], corners[1], corners[5], corners[4], -Vector3.UnitY);
                this.Quad(corners[4], corners[5], corners[7], corners[6], Vector3.UnitZ);
                this.Quad(corners[2], corners[3], corners[1], corners[0], -Vector3.UnitZ);
            }


            /* A round rod (or a cone when the radii differ) from one point to another, its ends closed. */
            public void Rod(Vector3 from, Vector3 to, float radius, float endRadius, int segments)
            {
                Vector3 axis = to - from;
                float length = axis.Length();
                if (length < 0.0001f)
                    return;

                axis /= length;
                Vector3 side = Math.Abs(axis.Z) < 0.9f ? Vector3.Normalize(Vector3.Cross(axis, Vector3.UnitZ)) : Vector3.Normalize(Vector3.Cross(axis, Vector3.UnitX));
                Vector3 up = Vector3.Cross(side, axis);
                float slope = (radius - endRadius) / length;

                for (int i = 0; i < segments; i++)
                {
                    float a0 = i * 2f * (float)Math.PI / segments;
                    float a1 = (i + 1) * 2f * (float)Math.PI / segments;
                    Vector3 d0 = side * (float)Math.Cos(a0) + up * (float)Math.Sin(a0);
                    Vector3 d1 = side * (float)Math.Cos(a1) + up * (float)Math.Sin(a1);
                    Vector3 n0 = Vector3.Normalize(d0 + axis * slope);
                    Vector3 n1 = Vector3.Normalize(d1 + axis * slope);

                    this.Triangle(from + d0 * radius, from + d1 * radius, to + d1 * endRadius, n0, n1, n1);
                    this.Triangle(from + d0 * radius, to + d1 * endRadius, to + d0 * endRadius, n0, n1, n0);
                    this.Triangle(from, from + d1 * radius, from + d0 * radius, -axis, -axis, -axis);
                    if (endRadius > 0f)
                        this.Triangle(to, to + d0 * endRadius, to + d1 * endRadius, axis, axis, axis);
                }
            }


            /* A rod through a list of points, for bent things like a hook or a chain. */
            public void Path(float radius, int segments, params Vector3[] points)
            {
                for (int i = 0; i + 1 < points.Length; i++)
                    this.Rod(points[i], points[i + 1], radius, radius, segments);
            }


            public void Ellipsoid(Vector3 center, Vector3 radii, int rings, int segments)
            {
                for (int ring = 0; ring < rings; ring++)
                {
                    float t0 = (float)Math.PI * ring / rings - (float)Math.PI / 2f;
                    float t1 = (float)Math.PI * (ring + 1) / rings - (float)Math.PI / 2f;
                    for (int i = 0; i < segments; i++)
                    {
                        float a0 = i * 2f * (float)Math.PI / segments;
                        float a1 = (i + 1) * 2f * (float)Math.PI / segments;
                        Vector3 p00 = Unit(t0, a0), p01 = Unit(t0, a1), p10 = Unit(t1, a0), p11 = Unit(t1, a1);
                        this.Triangle(center + p00 * radii, center + p01 * radii, center + p11 * radii, Normal(p00, radii), Normal(p01, radii), Normal(p11, radii));
                        this.Triangle(center + p00 * radii, center + p11 * radii, center + p10 * radii, Normal(p00, radii), Normal(p11, radii), Normal(p10, radii));
                    }
                }
            }


            /* Half a cylinder lying along y, its flat side down: a chest lid. */
            public void HalfCylinderY(Vector3 center, float length, float radius, int segments)
            {
                Vector3 half = new Vector3(0f, length / 2f, 0f);
                for (int i = 0; i < segments; i++)
                {
                    float a0 = (float)Math.PI * i / segments;
                    float a1 = (float)Math.PI * (i + 1) / segments;
                    Vector3 d0 = new Vector3((float)Math.Cos(a0), 0f, (float)Math.Sin(a0));
                    Vector3 d1 = new Vector3((float)Math.Cos(a1), 0f, (float)Math.Sin(a1));
                    this.Triangle(center - half + d0 * radius, center + half + d0 * radius, center + half + d1 * radius, d0, d0, d1);
                    this.Triangle(center - half + d0 * radius, center + half + d1 * radius, center - half + d1 * radius, d0, d1, d1);
                    this.Triangle(center - half, center - half + d1 * radius, center - half + d0 * radius, -Vector3.UnitY, -Vector3.UnitY, -Vector3.UnitY);
                    this.Triangle(center + half, center + half + d0 * radius, center + half + d1 * radius, Vector3.UnitY, Vector3.UnitY, Vector3.UnitY);
                }
            }


            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
            {
                this.Triangle(a, b, c, normal, normal, normal);
                this.Triangle(a, c, d, normal, normal, normal);
            }


            private void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc)
            {
                this.Add(a, na);
                this.Add(b, nb);
                this.Add(c, nc);
            }


            private void Add(Vector3 position, Vector3 normal)
            {
                Vertex vertex = new Vertex();
                vertex.Position = Vector3.Transform(position, this.transform);
                vertex.Normal = Vector3.Normalize(Vector3.TransformNormal(normal, this.transform));
                vertex.Color = this.Color;
                this.vertices.Add(vertex);
            }


            private static Vector3 Unit(float latitude, float longitude)
            {
                return new Vector3((float)(Math.Cos(latitude) * Math.Cos(longitude)), (float)(Math.Cos(latitude) * Math.Sin(longitude)), (float)Math.Sin(latitude));
            }


            private static Vector3 Normal(Vector3 unit, Vector3 radii)
            {
                return Vector3.Normalize(unit / radii);
            }
        }






        private static readonly Color metal = Color.FromArgb(104, 108, 114);
        private static readonly Color darkMetal = Color.FromArgb(58, 60, 64);
        private static readonly Color rust = Color.FromArgb(128, 74, 48);
        private static readonly Color wood = Color.FromArgb(146, 108, 70);
        private static readonly Color paleWood = Color.FromArgb(172, 136, 92);
        private static readonly Color darkWood = Color.FromArgb(88, 64, 44);
        private static readonly Color bone = Color.FromArgb(226, 218, 192);
        private static readonly Color concrete = Color.FromArgb(146, 142, 134);
        private static readonly Color stone = Color.FromArgb(108, 104, 98);
        private static readonly Color blood = Color.FromArgb(120, 16, 16);
        private static readonly Color shadow = Color.FromArgb(20, 18, 18);
        private static readonly Color skin = Color.FromArgb(206, 160, 128);
        private static readonly Color flame = Color.FromArgb(255, 176, 64);

        /* A standing pallet leans this many degrees off upright against the wall beside the gap it falls across. */
        private const float palletLean = 12f;

        /* The pallet's size in meters, lying flat from its hinge: length along y, width across x, deck boards on stringers this thick. */
        private const float palletLength = 2.0f;
        private const float palletWidth = 1.2f;
        private const float palletThickness = 0.15f;

        /* The hinge stands this far in from the end of the gap the pallet falls across. */
        private const float palletHingeInset = 0.25f;

        private static readonly Dictionary<SpawnKind, Vertex[]> models = new Dictionary<SpawnKind, Vertex[]>();
        private static readonly Dictionary<SpawnKind, float> heights = new Dictionary<SpawnKind, float>();






        /* Takes the standing pallet's own space (meters, lying flat from the hinge along +y, +z up) to the model's: stood up, leaning on the wall. */
        public static Matrix4x4 PalletPlacement
        {
            get { return Matrix4x4.CreateRotationX(ToRadians(90f + palletLean)) * Matrix4x4.CreateTranslation(0f, -palletLength / 2f + palletHingeInset, 0f); }
        }


        /* The middle and half size of the pallet's boards in its own space. */
        public static Vector3 PalletBoardsCenter
        {
            get { return new Vector3(0f, palletLength / 2f, palletThickness / 2f); }
        }


        public static Vector3 PalletBoardsHalfSize
        {
            get { return new Vector3(palletWidth / 2f, palletLength / 2f, palletThickness / 2f); }
        }


        /* The model's height in meters, so the marker can float above it. */
        public static float GetHeight(SpawnKind kind)
        {
            Vertex[] model = GetModel(kind);
            float height;
            if (heights.TryGetValue(kind, out height) == false)
            {
                height = model.Length == 0 ? 0f : model.Max(vertex => vertex.Position.Z);
                heights[kind] = height;
            }

            return height;
        }


        /*
            * Sends the model's triangles to OpenGL in Unreal units (cm), for the caller's matrix to place. Colors and normals are set per
            * vertex; begin and end are left to the caller (Triangles mode).
        */
        public static void Emit(SpawnKind kind)
        {
            Color current = Color.Empty;
            foreach (Vertex vertex in GetModel(kind))
            {
                if (vertex.Color != current)
                {
                    current = vertex.Color;
                    OpenGL.glColor4f(current.R / 255f, current.G / 255f, current.B / 255f, 1f);
                }

                OpenGL.glNormal3f(vertex.Normal.X, vertex.Normal.Y, vertex.Normal.Z);
                OpenGL.glVertex3f(vertex.Position.X * 100f, vertex.Position.Y * 100f, vertex.Position.Z * 100f);
            }
        }


        private static Vertex[] GetModel(SpawnKind kind)
        {
            Vertex[] model;
            if (models.TryGetValue(kind, out model))
                return model;

            Builder builder = new Builder();
            Color accent = SpawnKinds.GetColor(kind);
            switch (kind)
            {
                case SpawnKind.Generator:
                    BuildGenerator(builder, accent);
                    break;
                case SpawnKind.Totem:
                    BuildTotem(builder, accent);
                    break;
                case SpawnKind.Hook:
                    BuildHook(builder, accent);
                    break;
                case SpawnKind.Basement:
                    BuildBasement(builder, accent);
                    break;
                case SpawnKind.Chest:
                    BuildChest(builder, accent);
                    break;
                case SpawnKind.Hatch:
                    BuildHatch(builder, accent);
                    break;
                case SpawnKind.ExitGate:
                    BuildExitGate(builder, accent);
                    break;
                case SpawnKind.Pallet:
                    BuildPallet(builder, accent);
                    break;
                case SpawnKind.BreakableWall:
                    BuildBreakableWall(builder, accent);
                    break;
                case SpawnKind.Locker:
                    BuildLocker(builder, accent);
                    break;
                case SpawnKind.Window:
                    BuildWindow(builder, accent);
                    break;
                case SpawnKind.Survivor:
                    BuildPerson(builder, accent, false);
                    break;
                case SpawnKind.Killer:
                    BuildPerson(builder, accent, true);
                    break;
                case SpawnKind.KillerItem:
                    BuildTrap(builder, accent);
                    break;
            }

            model = builder.Vertices;
            models[kind] = model;
            return model;
        }






        /* An engine on skids: a block with three pistons, a fuel tank, a flywheel and a lamp on a pole that lights up when it's done. */
        private static void BuildGenerator(Builder b, Color accent)
        {
            b.Color = darkMetal;
            b.Box(-0.38f, 0f, 0.05f, 0.12f, 1.7f, 0.1f);
            b.Box(0.38f, 0f, 0.05f, 0.12f, 1.7f, 0.1f);
            b.Box(0f, 0f, 0.14f, 0.95f, 1.6f, 0.08f);

            b.Color = metal;
            b.Box(0f, -0.05f, 0.55f, 0.8f, 1.1f, 0.75f);
            b.Color = darkMetal;
            b.Box(0.41f, -0.05f, 0.55f, 0.02f, 0.9f, 0.5f);
            b.Box(0f, -0.05f, 0.95f, 0.7f, 0.9f, 0.06f);

            b.Color = rust;
            b.Rod(new Vector3(-0.2f, -0.55f, 1.2f), new Vector3(-0.2f, 0.45f, 1.2f), 0.2f, 0.2f, 14);

            for (int i = 0; i < 3; i++)
            {
                float y = -0.4f + i * 0.3f;
                b.Color = accent;
                b.Rod(new Vector3(0.2f, y, 0.98f), new Vector3(0.2f, y, 1.32f), 0.075f, 0.075f, 10);
                b.Color = metal;
                b.Rod(new Vector3(0.2f, y, 1.32f), new Vector3(0.2f, y, 1.4f), 0.09f, 0.09f, 10);
            }

            b.Color = darkMetal;
            b.Rod(new Vector3(0f, 0.52f, 0.6f), new Vector3(0f, 0.66f, 0.6f), 0.34f, 0.34f, 18);
            b.Color = metal;
            b.Rod(new Vector3(0f, 0.66f, 0.6f), new Vector3(0f, 0.72f, 0.6f), 0.08f, 0.08f, 8);
            b.Path(0.035f, 6, new Vector3(-0.3f, -0.45f, 0.9f), new Vector3(-0.3f, -0.45f, 1.55f), new Vector3(-0.38f, -0.45f, 1.65f));

            b.Color = darkMetal;
            b.Rod(new Vector3(0.38f, 0.7f, 0.1f), new Vector3(0.38f, 0.7f, 2.0f), 0.035f, 0.035f, 8);
            b.Rod(new Vector3(0.38f, 0.7f, 2.0f), new Vector3(0.38f, 0.7f, 2.16f), 0.12f, 0.06f, 12);
            b.Color = accent;
            b.Ellipsoid(new Vector3(0.38f, 0.7f, 1.98f), new Vector3(0.08f, 0.08f, 0.08f), 6, 10);
        }


        /* A dull totem: a skull on a post wrapped in sticks and bones, stones and candles around its foot. */
        private static void BuildTotem(Builder b, Color accent)
        {
            b.Color = stone;
            for (int i = 0; i < 7; i++)
            {
                double angle = i * Math.PI * 2 / 7 + 0.3;
                float radius = 0.34f + (i % 2) * 0.06f;
                b.Ellipsoid(new Vector3((float)Math.Cos(angle) * radius, (float)Math.Sin(angle) * radius, 0.04f), new Vector3(0.12f, 0.1f, 0.08f), 4, 8);
            }

            b.Color = darkWood;
            b.Rod(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 1.32f), 0.05f, 0.04f, 8);
            for (int i = 0; i < 6; i++)
            {
                double angle = i * Math.PI / 3;
                b.Rod(new Vector3((float)Math.Cos(angle) * 0.28f, (float)Math.Sin(angle) * 0.28f, 0f), new Vector3((float)Math.Cos(angle + 0.5) * 0.05f, (float)Math.Sin(angle + 0.5) * 0.05f, 1.05f), 0.022f, 0.018f, 6);
            }
            b.Rod(new Vector3(0f, -0.36f, 0.92f), new Vector3(0f, 0.36f, 0.98f), 0.025f, 0.025f, 6);

            b.Color = bone;
            b.Rod(new Vector3(0.02f, -0.3f, 0.92f), new Vector3(0.02f, -0.32f, 0.62f), 0.018f, 0.014f, 6);
            b.Rod(new Vector3(0.02f, 0.3f, 0.96f), new Vector3(0.02f, 0.33f, 0.7f), 0.018f, 0.014f, 6);
            b.Rod(new Vector3(0.06f, -0.12f, 0.55f), new Vector3(0.06f, 0.12f, 0.6f), 0.02f, 0.02f, 6);

            b.Ellipsoid(new Vector3(0.02f, 0f, 1.44f), new Vector3(0.12f, 0.11f, 0.13f), 8, 12);
            b.Box(0.08f, 0f, 1.3f, 0.1f, 0.13f, 0.06f);
            b.Color = shadow;
            b.Ellipsoid(new Vector3(0.12f, -0.045f, 1.46f), new Vector3(0.025f, 0.03f, 0.03f), 4, 6);
            b.Ellipsoid(new Vector3(0.12f, 0.045f, 1.46f), new Vector3(0.025f, 0.03f, 0.03f), 4, 6);

            for (int i = 0; i < 3; i++)
            {
                double angle = i * Math.PI * 2 / 3 + 1.0;
                Vector3 foot = new Vector3((float)Math.Cos(angle) * 0.2f, (float)Math.Sin(angle) * 0.2f, 0f);
                float height = 0.12f + i * 0.05f;
                b.Color = accent;
                b.Rod(foot, foot + new Vector3(0f, 0f, height), 0.03f, 0.03f, 8);
                b.Color = flame;
                b.Rod(foot + new Vector3(0f, 0f, height), foot + new Vector3(0f, 0f, height + 0.06f), 0.018f, 0f, 6);
            }
        }


        /* A meat hook hung from the arm of a tall post standing on a ring of stones, blood under it. */
        private static void BuildHook(Builder b, Color accent)
        {
            b.Color = stone;
            b.Rod(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 0.16f), 0.45f, 0.34f, 10);

            b.Color = darkWood;
            b.Rod(new Vector3(0f, 0f, 0.1f), new Vector3(0f, 0f, 3.0f), 0.09f, 0.08f, 10);
            b.Rod(new Vector3(-0.08f, 0f, 2.88f), new Vector3(0.9f, 0f, 2.88f), 0.07f, 0.06f, 8);
            b.Rod(new Vector3(0f, 0f, 2.25f), new Vector3(0.55f, 0f, 2.86f), 0.045f, 0.04f, 8);

            b.Color = metal;
            b.Path(0.018f, 6, new Vector3(0.78f, 0f, 2.84f), new Vector3(0.78f, 0f, 2.3f));
            b.Path(0.03f, 8, new Vector3(0.78f, 0f, 2.3f), new Vector3(0.78f, 0f, 2.12f), new Vector3(0.82f, 0f, 2.02f), new Vector3(0.92f, 0f, 2.0f), new Vector3(1.0f, 0f, 2.06f), new Vector3(1.03f, 0f, 2.16f));
            b.Rod(new Vector3(1.03f, 0f, 2.16f), new Vector3(1.02f, 0f, 2.26f), 0.03f, 0f, 8);

            b.Color = accent;
            b.Ellipsoid(new Vector3(0.82f, 0.05f, 0.01f), new Vector3(0.38f, 0.3f, 0.01f), 3, 14);
            b.Color = blood;
            b.Ellipsoid(new Vector3(0.9f, -0.08f, 0.015f), new Vector3(0.18f, 0.14f, 0.012f), 3, 10);
        }


        /* The stairs down into the basement: a dark opening with steps and a railing, and one of its hooks beside it. */
        private static void BuildBasement(Builder b, Color accent)
        {
            b.Color = shadow;
            b.Box(0f, 0f, 0.01f, 2.8f, 1.5f, 0.02f);
            for (int i = 0; i < 6; i++)
            {
                b.Color = i % 2 == 0 ? Color.FromArgb(54, 46, 42) : Color.FromArgb(38, 32, 30);
                b.Box(-1.15f + i * 0.42f, 0f, 0.025f, 0.4f, 1.3f, 0.01f);
            }

            b.Color = darkWood;
            foreach (float y in new float[] { -0.8f, 0.8f })
            {
                b.Box(0f, y, 0.06f, 2.9f, 0.12f, 0.12f);
                for (int i = 0; i < 4; i++)
                    b.Rod(new Vector3(-1.35f + i * 0.9f, y, 0.1f), new Vector3(-1.35f + i * 0.9f, y, 1.0f), 0.035f, 0.035f, 6);
                b.Rod(new Vector3(-1.4f, y, 1.0f), new Vector3(1.4f, y, 1.0f), 0.03f, 0.03f, 6);
            }
            b.Box(-1.45f, 0f, 0.06f, 0.12f, 1.72f, 0.12f);
            b.Rod(new Vector3(-1.4f, -0.8f, 1.0f), new Vector3(-1.4f, 0.8f, 1.0f), 0.03f, 0.03f, 6);

            b.Push(new Vector3(-0.2f, 1.6f, 0f), 90f, 0f, 0f);
            BuildHook(b, accent);
            b.Pop();
        }


        /* A wooden chest with a rounded lid, iron bands and a lock in front. */
        private static void BuildChest(Builder b, Color accent)
        {
            b.Color = wood;
            b.Box(0f, 0f, 0.24f, 0.58f, 1.0f, 0.44f);
            b.Color = darkWood;
            b.Box(0f, 0f, 0.035f, 0.62f, 1.04f, 0.07f);
            b.HalfCylinderY(new Vector3(0f, 0f, 0.46f), 1.02f, 0.3f, 12);

            b.Color = darkMetal;
            foreach (float y in new float[] { -0.36f, 0.36f })
            {
                b.Box(0f, y, 0.24f, 0.6f, 0.06f, 0.46f);
                b.HalfCylinderY(new Vector3(0f, y, 0.46f), 0.06f, 0.315f, 12);
            }
            b.Box(0f, -0.52f, 0.3f, 0.12f, 0.04f, 0.05f);
            b.Box(0f, 0.52f, 0.3f, 0.12f, 0.04f, 0.05f);

            b.Color = accent;
            b.Box(0.31f, 0f, 0.42f, 0.05f, 0.14f, 0.16f);
            b.Color = shadow;
            b.Box(0.335f, 0f, 0.4f, 0.01f, 0.03f, 0.06f);
        }


        /* A square iron trapdoor set in a stone frame, ribbed, riveted, with a ring handle. */
        private static void BuildHatch(Builder b, Color accent)
        {
            b.Color = concrete;
            b.Box(0f, -0.72f, 0.05f, 1.56f, 0.12f, 0.1f);
            b.Box(0f, 0.72f, 0.05f, 1.56f, 0.12f, 0.1f);
            b.Box(-0.72f, 0f, 0.05f, 0.12f, 1.32f, 0.1f);
            b.Box(0.72f, 0f, 0.05f, 0.12f, 1.32f, 0.1f);

            b.Color = darkMetal;
            b.Box(0f, 0f, 0.06f, 1.32f, 1.32f, 0.06f);
            b.Color = rust;
            foreach (float offset in new float[] { -0.4f, 0f, 0.4f })
            {
                b.Box(offset, 0f, 0.1f, 0.06f, 1.26f, 0.03f);
                b.Box(0f, offset, 0.1f, 1.26f, 0.06f, 0.03f);
            }

            b.Color = metal;
            for (int i = 0; i < 4; i++)
            {
                float x = (i & 1) == 0 ? -0.58f : 0.58f;
                float y = (i & 2) == 0 ? -0.58f : 0.58f;
                b.Ellipsoid(new Vector3(x, y, 0.1f), new Vector3(0.03f, 0.03f, 0.02f), 3, 6);
            }

            b.Color = accent;
            b.Path(0.025f, 6, new Vector3(0.45f, -0.15f, 0.11f), new Vector3(0.52f, -0.1f, 0.13f), new Vector3(0.55f, 0f, 0.14f), new Vector3(0.52f, 0.1f, 0.13f), new Vector3(0.45f, 0.15f, 0.11f));
        }


        /* Where the middle of the gate is from the gate actor's origin, along its wall (meters, as BP_EscapeBase's door panels say). */
        private const float gateCenterOffset = -2.2f;


        /* Two concrete pillars and a lintel around a pair of barred sliding doors, the switch box with its three lights on the left pillar. */
        private static void BuildExitGate(Builder b, Color accent)
        {
            /*
                * The game's gate actor (BP_EscapeBase) has its origin at one side of the gate, not its middle: the closed doors span
                * y -4.2 m to -0.2 m and the switch sits at the -y end. The model is built about its own middle and moved there.
            */
            b.Push(new Vector3(0f, gateCenterOffset, 0f), 0f, 0f, 0f);
            b.Color = concrete;
            foreach (float y in new float[] { -3.25f, 3.25f })
            {
                b.Box(0f, y, 1.95f, 0.9f, 0.9f, 3.9f);
                b.Box(0f, y, 3.98f, 1.0f, 1.0f, 0.16f);
                b.Box(0f, y, 0.1f, 1.0f, 1.0f, 0.2f);
            }
            b.Box(0f, 0f, 3.65f, 0.8f, 5.6f, 0.5f);

            b.Color = darkMetal;
            b.Box(0f, 0f, 0.03f, 0.4f, 5.6f, 0.06f);
            foreach (float side in new float[] { -1f, 1f })
            {
                float center = side * 1.4f;
                b.Color = darkMetal;
                b.Box(0f, center, 3.3f, 0.16f, 2.76f, 0.16f);
                b.Box(0f, center, 0.18f, 0.16f, 2.76f, 0.16f);
                b.Box(0f, center, 1.7f, 0.12f, 2.76f, 0.12f);
                b.Box(0f, side * 2.74f, 1.74f, 0.16f, 0.14f, 3.2f);
                b.Box(0f, side * 0.07f, 1.74f, 0.16f, 0.14f, 3.2f);

                b.Color = metal;
                for (int i = 1; i < 9; i++)
                {
                    float y = side * (0.07f + i * 0.3f);
                    b.Rod(new Vector3(0f, y, 0.24f), new Vector3(0f, y, 3.24f), 0.03f, 0.03f, 6);
                }
            }

            b.Color = darkMetal;
            b.Box(-0.55f, -3.25f, 1.3f, 0.22f, 0.5f, 0.7f);
            b.Color = metal;
            b.Rod(new Vector3(-0.66f, -3.25f, 1.25f), new Vector3(-0.86f, -3.25f, 1.45f), 0.025f, 0.025f, 6);
            b.Color = shadow;
            b.Ellipsoid(new Vector3(-0.86f, -3.25f, 1.45f), new Vector3(0.04f, 0.04f, 0.04f), 4, 6);

            b.Color = accent;
            for (int i = 0; i < 3; i++)
                b.Ellipsoid(new Vector3(-0.47f, -3.43f + i * 0.18f, 2.0f), new Vector3(0.05f, 0.06f, 0.06f), 5, 8);
            b.Color = darkMetal;
            b.Box(-0.46f, -3.25f, 2.0f, 0.04f, 0.6f, 0.16f);

            b.Pop();
        }


        /*
            * A standing pallet: deck boards on three stringers, hinged on its bottom edge a little in from the left end of the gap and leaning
            * on the wall there. Pulled down it turns about that edge and lies across the gap, over the spawn point.
        */
        private static void BuildPallet(Builder b, Color accent)
        {
            const float length = palletLength;
            const float width = palletWidth;

            b.Push(new Vector3(0f, -length / 2f + palletHingeInset, 0f), 0f, 0f, 90f + palletLean);

            /* Built lying flat from the hinge (y = 0) along +y; the roll stands +y up, leaning towards -y. The deck boards face the gap. */
            b.Color = darkWood;
            foreach (float x in new float[] { -width / 2f + 0.06f, 0f, width / 2f - 0.06f })
                b.Box(x, length / 2f, 0.10f, 0.1f, length, 0.1f);

            for (int i = 0; i < 7; i++)
            {
                b.Color = i % 3 == 1 ? paleWood : wood;
                float y = 0.1f + i * (length - 0.2f) / 6f;
                b.Box(0f, y, 0.025f, width, 0.18f, 0.05f);
            }

            b.Color = accent;
            b.Box(0f, length - 0.1f, -0.005f, width * 0.5f, 0.05f, 0.012f);
            b.Pop();
        }


        /* A boarded-up wall section, its planks splintered at the top, the cross boards in the legend color. */
        private static void BuildBreakableWall(Builder b, Color accent)
        {
            b.Color = darkWood;
            b.Box(0f, -1.05f, 1.3f, 0.3f, 0.16f, 2.6f);
            b.Box(0f, 1.05f, 1.3f, 0.3f, 0.16f, 2.6f);
            b.Box(0f, 0f, 2.54f, 0.3f, 2.26f, 0.14f);

            float[] heights = { 2.3f, 2.05f, 2.4f, 1.9f, 2.25f, 2.42f, 2.0f, 2.35f };
            for (int i = 0; i < heights.Length; i++)
            {
                b.Color = i % 2 == 0 ? wood : paleWood;
                float y = -0.875f + i * 0.25f;
                b.Box(0f, y, heights[i] / 2f, 0.08f, 0.22f, heights[i]);
            }

            b.Color = accent;
            b.Push(new Vector3(0.07f, 0f, 0.9f), 0f, 0f, 22f);
            b.Box(0f, 0f, 0f, 0.05f, 2.1f, 0.18f);
            b.Pop();
            b.Push(new Vector3(0.07f, 0f, 1.55f), 0f, 0f, -18f);
            b.Box(0f, 0f, 0f, 0.05f, 2.1f, 0.18f);
            b.Pop();
        }


        /* A tall metal locker on short legs, its door facing forward with vents at the top and a handle. */
        private static void BuildLocker(Builder b, Color accent)
        {
            Color body = Color.FromArgb(accent.R * 3 / 5 + 20, accent.G * 3 / 5 + 20, accent.B * 3 / 5 + 20);

            b.Color = darkMetal;
            foreach (float x in new float[] { -0.26f, 0.26f })
                foreach (float y in new float[] { -0.38f, 0.38f })
                    b.Box(y, -x, 0.04f, 0.05f, 0.05f, 0.08f);

            b.Color = body;
            b.Box(0f, 0f, 1.1f, 0.86f, 0.6f, 2.04f);
            b.Box(0f, 0f, 2.14f, 0.9f, 0.64f, 0.04f);

            b.Color = accent;
            b.Box(0f, -0.31f, 1.08f, 0.76f, 0.03f, 1.9f);

            b.Color = shadow;
            for (int i = 0; i < 5; i++)
                b.Box(0f, -0.33f, 1.78f + i * 0.055f, 0.5f, 0.01f, 0.022f);
            for (int i = 0; i < 3; i++)
                b.Box(0f, -0.33f, 0.3f + i * 0.055f, 0.5f, 0.01f, 0.022f);

            b.Color = metal;
            b.Box(0.3f, -0.34f, 1.1f, 0.04f, 0.04f, 0.22f);
            b.Box(-0.385f, -0.33f, 1.6f, 0.03f, 0.03f, 0.14f);
            b.Box(-0.385f, -0.33f, 0.6f, 0.03f, 0.03f, 0.14f);
        }


        /* A vaultable window: wall on both sides, a sill at hip height in the legend color and a lintel above, its frame in dark wood. */
        private static void BuildWindow(Builder b, Color accent)
        {
            b.Color = concrete;
            b.Box(0f, -1.0f, 1.25f, 0.3f, 0.7f, 2.5f);
            b.Box(0f, 1.0f, 1.25f, 0.3f, 0.7f, 2.5f);
            b.Box(0f, 0f, 2.3f, 0.3f, 1.3f, 0.4f);
            b.Box(0f, 0f, 0.42f, 0.3f, 1.3f, 0.84f);

            b.Color = darkWood;
            b.Box(0f, -0.62f, 1.46f, 0.34f, 0.08f, 1.24f);
            b.Box(0f, 0.62f, 1.46f, 0.34f, 0.08f, 1.24f);
            b.Box(0f, 0f, 2.08f, 0.34f, 1.32f, 0.08f);

            b.Color = accent;
            b.Box(0f, 0f, 0.87f, 0.38f, 1.3f, 0.06f);

            b.Color = Color.FromArgb(150, 170, 176);
            b.Push(new Vector3(0f, -0.48f, 1.96f), 0f, 0f, 0f);
            b.Box(0f, 0f, 0f, 0.02f, 0.2f, 0.16f);
            b.Pop();
            b.Push(new Vector3(0f, 0.5f, 1.2f), 0f, 0f, 0f);
            b.Box(0f, 0f, 0f, 0.02f, 0.16f, 0.3f);
            b.Pop();
        }


        /*
            * A person standing ready, facing forward: a survivor about 1.75 m tall in clothes of the legend color, or a bigger, hunched killer
            * with a pale mask and a blade in the right hand.
        */
        private static void BuildPerson(Builder b, Color accent, bool isKiller)
        {
            float s = isKiller ? 1.18f : 1f;
            Color clothes = accent;
            Color trousers = isKiller ? Color.FromArgb(46, 40, 40) : Color.FromArgb(58, 70, 96);

            b.Color = trousers;
            foreach (float side in new float[] { -1f, 1f })
                b.Rod(new Vector3(0f, side * 0.1f * s, 0.92f * s), new Vector3(0.02f * s, side * 0.12f * s, 0.1f * s), 0.075f * s, 0.06f * s, 8);

            b.Color = shadow;
            foreach (float side in new float[] { -1f, 1f })
                b.Box(0.06f * s, side * 0.12f * s, 0.05f * s, 0.26f * s, 0.1f * s, 0.1f * s);

            /* The hips stay over the legs; a killer's chest, arms and head lean forward from them, the hunch turning about the hips. */
            float hip = 0.95f * s;
            b.Color = clothes;
            b.Box(0f, 0f, hip, 0.24f * s, 0.36f * s, 0.12f * s);

            b.Push(new Vector3(0f, 0f, hip), 0f, isKiller ? 12f : 0f, 0f);
            b.Push(new Vector3(0f, 0f, -hip), 0f, 0f, 0f);
            b.Ellipsoid(new Vector3(0f, 0f, 1.22f * s), new Vector3(0.15f * s, 0.24f * s, 0.34f * s), 8, 12);

            foreach (float side in new float[] { -1f, 1f })
            {
                b.Color = clothes;
                b.Rod(new Vector3(0f, side * 0.24f * s, 1.45f * s), new Vector3(0.05f * s, side * 0.3f * s, 1.1f * s), 0.06f * s, 0.055f * s, 8);
                b.Color = skin;
                b.Rod(new Vector3(0.05f * s, side * 0.3f * s, 1.1f * s), new Vector3(0.12f * s, side * 0.3f * s, 0.86f * s), 0.05f * s, 0.045f * s, 8);
            }

            b.Color = skin;
            b.Rod(new Vector3(0f, 0f, 1.52f * s), new Vector3(0f, 0f, 1.6f * s), 0.05f * s, 0.05f * s, 8);
            b.Color = isKiller ? bone : skin;
            b.Ellipsoid(new Vector3(0.01f * s, 0f, 1.68f * s), new Vector3(0.11f * s, 0.1f * s, 0.12f * s), 8, 12);
            if (isKiller)
            {
                b.Color = shadow;
                b.Ellipsoid(new Vector3(0.1f * s, -0.04f * s, 1.7f * s), new Vector3(0.02f, 0.025f, 0.02f), 4, 6);
                b.Ellipsoid(new Vector3(0.1f * s, 0.04f * s, 1.7f * s), new Vector3(0.02f, 0.025f, 0.02f), 4, 6);
            }
            else
            {
                b.Color = Color.FromArgb(70, 48, 34);
                b.Ellipsoid(new Vector3(-0.01f, 0f, 1.73f), new Vector3(0.115f, 0.105f, 0.09f), 6, 12);
            }

            /* The blade in the right hand, where the forearm ends, held pointing forward and down; it leans with the body. */
            if (isKiller)
            {
                b.Push(new Vector3(0.12f * s, 0.3f * s, 0.86f * s), 0f, 30f, 0f);
                b.Color = darkWood;
                b.Box(0f, 0f, 0f, 0.12f, 0.04f, 0.05f);
                b.Color = metal;
                b.Box(0.36f, 0f, 0f, 0.6f, 0.02f, 0.12f);
                b.Pop();
            }

            b.Pop();
            b.Pop();
        }


        /* A bear trap: two jaws ringed with teeth on a base plate, chained to a stake. */
        private static void BuildTrap(Builder b, Color accent)
        {
            const int teeth = 16;
            const float radius = 0.3f;

            b.Color = accent;
            b.Rod(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 0.04f), 0.14f, 0.12f, 12);

            b.Color = darkMetal;
            b.Rod(new Vector3(-0.42f, 0f, 0.03f), new Vector3(0.42f, 0f, 0.03f), 0.02f, 0.02f, 6);
            b.Box(-0.42f, 0f, 0.03f, 0.08f, 0.14f, 0.05f);
            b.Box(0.42f, 0f, 0.03f, 0.08f, 0.14f, 0.05f);

            b.Color = metal;
            for (int i = 0; i < teeth; i++)
            {
                double a0 = i * Math.PI * 2 / teeth;
                double a1 = (i + 1) * Math.PI * 2 / teeth;
                Vector3 p0 = new Vector3((float)Math.Cos(a0) * radius, (float)Math.Sin(a0) * radius, 0.05f);
                Vector3 p1 = new Vector3((float)Math.Cos(a1) * radius, (float)Math.Sin(a1) * radius, 0.05f);
                b.Rod(p0, p1, 0.022f, 0.022f, 6);
                b.Rod(p0, p0 * 0.88f + new Vector3(0f, 0f, 0.1f), 0.025f, 0f, 5);
            }

            b.Color = darkMetal;
            b.Path(0.012f, 5, new Vector3(-0.42f, 0f, 0.03f), new Vector3(-0.55f, 0.08f, 0.02f), new Vector3(-0.68f, 0.02f, 0.02f), new Vector3(-0.78f, 0.1f, 0.02f));
            b.Rod(new Vector3(-0.8f, 0.1f, 0.12f), new Vector3(-0.8f, 0.1f, -0.05f), 0.03f, 0.01f, 6);
        }


        private static float ToRadians(float degrees)
        {
            return degrees * (float)Math.PI / 180f;
        }
    }
}
