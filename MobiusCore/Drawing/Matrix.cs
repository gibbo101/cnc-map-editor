using SkiaSharp;

namespace System.Drawing.Drawing2D
{
    public sealed class Matrix : IDisposable
    {
        internal SKMatrix Skia = SKMatrix.CreateIdentity();
        public Matrix() { }
        public void Scale(float sx, float sy) => Skia = Skia.PreConcat(SKMatrix.CreateScale(sx, sy));
        public void Translate(float dx, float dy) => Skia = Skia.PreConcat(SKMatrix.CreateTranslation(dx, dy));
        public void Rotate(float degrees) => Skia = Skia.PreConcat(SKMatrix.CreateRotationDegrees(degrees));
        public void Reset() => Skia = SKMatrix.CreateIdentity();
        public bool IsIdentity => Skia.IsIdentity;
        /// <summary>True when all this does is shift by whole pixels, or nothing at all.</summary>
        internal bool IsWholePixelShift => Skia.ScaleX == 1 && Skia.ScaleY == 1 && Skia.SkewX == 0 && Skia.SkewY == 0 && Skia.Persp0 == 0 && Skia.Persp1 == 0 && Skia.Persp2 == 1
            && Skia.TransX == (int)Skia.TransX && Skia.TransY == (int)Skia.TransY;
        public void Dispose() { }
    }
}
