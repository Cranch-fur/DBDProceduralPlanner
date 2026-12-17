using System;
using System.Runtime.InteropServices;






namespace DBDProceduralPlanner
{
    /*
        * The parts of OpenGL 1.1 the 3D view uses, straight from opengl32.dll. Every Windows version has them, Wine too,
        * so the program needs no graphics library of its own and runs even on the software renderer Windows falls back to.
    */
    internal static class OpenGL
    {
        public const uint ColorBufferBit = 0x4000;
        public const uint DepthBufferBit = 0x0100;

        public const uint Lines = 0x0001;
        public const uint Triangles = 0x0004;
        public const uint LineLoop = 0x0002;

        public const uint DepthTest = 0x0B71;
        public const uint Lighting = 0x0B50;
        public const uint Light0 = 0x4000;
        public const uint ColorMaterial = 0x0B57;
        public const uint Normalize = 0x0BA1;
        public const uint CullFace = 0x0B44;
        public const uint Blend = 0x0BE2;
        public const uint LineSmooth = 0x0B20;
        public const uint PolygonOffsetFill = 0x8037;

        public const uint Projection = 0x1701;
        public const uint ModelView = 0x1700;

        public const uint Ambient = 0x1200;
        public const uint Diffuse = 0x1201;
        public const uint Position = 0x1203;
        public const uint AmbientAndDiffuse = 0x1602;
        public const uint FrontAndBack = 0x0408;
        public const uint LightModelAmbient = 0x0B53;
        public const uint LightModelTwoSide = 0x0B52;

        public const uint SourceAlpha = 0x0302;
        public const uint OneMinusSourceAlpha = 0x0303;
        public const uint LessOrEqual = 0x0203;
        public const uint Smooth = 0x1D01;
        public const uint Compile = 0x1300;
        public const uint Quads = 0x0007;
        public const uint Texture2D = 0x0DE1;
        public const uint TextureMinFilter = 0x2801;
        public const uint TextureMagFilter = 0x2800;
        public const uint TextureWrapS = 0x2802;
        public const uint TextureWrapT = 0x2803;
        public const int Linear = 0x2601;
        public const int ClampToEdge = 0x812F;
        public const int Clamp = 0x2900;
        public const uint Rgba = 0x1908;
        public const uint UnsignedByte = 0x1401;
        public const uint UnpackAlignment = 0x0CF5;

        public const uint DrawToWindow = 0x00000004;
        public const uint SupportOpenGL = 0x00000020;
        public const uint DoubleBuffer = 0x00000001;
        public const byte TypeRgba = 0;
        public const byte MainPlane = 0;


        [StructLayout(LayoutKind.Sequential)]
        public struct PixelFormatDescriptor
        {
            public ushort Size;
            public ushort Version;
            public uint Flags;
            public byte PixelType;
            public byte ColorBits;
            public byte RedBits;
            public byte RedShift;
            public byte GreenBits;
            public byte GreenShift;
            public byte BlueBits;
            public byte BlueShift;
            public byte AlphaBits;
            public byte AlphaShift;
            public byte AccumBits;
            public byte AccumRedBits;
            public byte AccumGreenBits;
            public byte AccumBlueBits;
            public byte AccumAlphaBits;
            public byte DepthBits;
            public byte StencilBits;
            public byte AuxBuffers;
            public byte LayerType;
            public byte Reserved;
            public uint LayerMask;
            public uint VisibleMask;
            public uint DamageMask;
        }


        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadLibrary(string fileName);

        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr window);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr window, IntPtr deviceContext);

        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern int ChoosePixelFormat(IntPtr deviceContext, ref PixelFormatDescriptor descriptor);

        [DllImport("gdi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetPixelFormat(IntPtr deviceContext, int format, ref PixelFormatDescriptor descriptor);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SwapBuffers(IntPtr deviceContext);

        [DllImport("opengl32.dll", SetLastError = true)]
        public static extern IntPtr wglCreateContext(IntPtr deviceContext);

        [DllImport("opengl32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool wglMakeCurrent(IntPtr deviceContext, IntPtr renderContext);

        [DllImport("opengl32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool wglDeleteContext(IntPtr renderContext);


        [DllImport("opengl32.dll")]
        public static extern void glViewport(int x, int y, int width, int height);

        [DllImport("opengl32.dll")]
        public static extern void glClearColor(float red, float green, float blue, float alpha);

        [DllImport("opengl32.dll")]
        public static extern void glClear(uint mask);

        [DllImport("opengl32.dll")]
        public static extern void glEnable(uint capability);

        [DllImport("opengl32.dll")]
        public static extern void glDisable(uint capability);

        [DllImport("opengl32.dll")]
        public static extern void glMatrixMode(uint mode);

        [DllImport("opengl32.dll")]
        public static extern void glLoadIdentity();

        [DllImport("opengl32.dll")]
        public static extern void glLoadMatrixf(float[] matrix);

        [DllImport("opengl32.dll")]
        public static extern void glBegin(uint mode);

        [DllImport("opengl32.dll")]
        public static extern void glEnd();

        [DllImport("opengl32.dll")]
        public static extern void glVertex3f(float x, float y, float z);

        [DllImport("opengl32.dll")]
        public static extern void glNormal3f(float x, float y, float z);

        [DllImport("opengl32.dll")]
        public static extern void glColor4f(float red, float green, float blue, float alpha);

        [DllImport("opengl32.dll")]
        public static extern void glLightfv(uint light, uint parameter, float[] values);

        [DllImport("opengl32.dll")]
        public static extern void glLightModelfv(uint parameter, float[] values);

        [DllImport("opengl32.dll")]
        public static extern void glColorMaterial(uint face, uint mode);

        [DllImport("opengl32.dll")]
        public static extern void glShadeModel(uint mode);

        [DllImport("opengl32.dll")]
        public static extern void glBlendFunc(uint source, uint destination);

        [DllImport("opengl32.dll")]
        public static extern void glDepthFunc(uint function);

        [DllImport("opengl32.dll")]
        public static extern void glDepthMask(byte isWritten);

        [DllImport("opengl32.dll")]
        public static extern void glLineWidth(float width);

        [DllImport("opengl32.dll")]
        public static extern void glPolygonOffset(float factor, float units);

        [DllImport("opengl32.dll")]
        public static extern uint glGenLists(int range);

        [DllImport("opengl32.dll")]
        public static extern void glNewList(uint list, uint mode);

        [DllImport("opengl32.dll")]
        public static extern void glEndList();

        [DllImport("opengl32.dll")]
        public static extern void glCallList(uint list);

        [DllImport("opengl32.dll")]
        public static extern void glDeleteLists(uint list, int range);

        [DllImport("opengl32.dll")]
        public static extern void glPushMatrix();

        [DllImport("opengl32.dll")]
        public static extern void glPopMatrix();

        [DllImport("opengl32.dll")]
        public static extern void glMultMatrixf(float[] matrix);

        [DllImport("opengl32.dll")]
        public static extern void glOrtho(double left, double right, double bottom, double top, double near, double far);

        [DllImport("opengl32.dll")]
        public static extern void glGenTextures(int count, uint[] textures);

        [DllImport("opengl32.dll")]
        public static extern void glDeleteTextures(int count, uint[] textures);

        [DllImport("opengl32.dll")]
        public static extern void glBindTexture(uint target, uint texture);

        [DllImport("opengl32.dll")]
        public static extern void glTexParameteri(uint target, uint parameter, int value);

        [DllImport("opengl32.dll")]
        public static extern void glPixelStorei(uint parameter, int value);

        [DllImport("opengl32.dll")]
        public static extern void glTexImage2D(uint target, int level, int internalFormat, int width, int height, int border, uint format, uint type, byte[] pixels);

        [DllImport("opengl32.dll")]
        public static extern void glTexCoord2f(float s, float t);

        [DllImport("opengl32.dll")]
        public static extern void glVertex2f(float x, float y);
    }
}
