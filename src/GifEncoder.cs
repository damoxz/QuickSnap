using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace QuickSnap
{
    // GIF89a 编码器（4.6）：固定调色板 + LZW；挂起帧机制把静止时长累加到上一帧
    internal sealed class GifEncoder : IDisposable
    {
        private const int TableSize = 8192;   // LZW 字典开放寻址表，装载率 < 0.5

        private readonly int _width, _height, _loopCount;
        private readonly byte[] _palette = new byte[256 * 3];
        private readonly MemoryStream _out = new MemoryStream();

        private bool _headerWritten;
        private bool _finished;
        private bool _disposed;
        private byte[] _pending;        // 挂起帧的索引缓冲（宽×高 字节）
        private int _pendingDelay;      // 单位 1/100 秒

        public GifEncoder(int width, int height, int loopCount)
        {
            if (width < 1 || width > 65535) throw new ArgumentOutOfRangeException("width");
            if (height < 1 || height > 65535) throw new ArgumentOutOfRangeException("height");
            _width = width;
            _height = height;
            _loopCount = loopCount < 0 ? 0 : loopCount;
            BuildPalette();
        }

        // 0~215 色立方（色阶 0/51/102/153/204/255），216~255 四十级灰度
        private void BuildPalette()
        {
            int[] levels = { 0, 51, 102, 153, 204, 255 };
            int p = 0;
            for (int r = 0; r < 6; r++)
                for (int g = 0; g < 6; g++)
                    for (int b = 0; b < 6; b++)
                    {
                        _palette[p++] = (byte)levels[r];
                        _palette[p++] = (byte)levels[g];
                        _palette[p++] = (byte)levels[b];
                    }
            for (int i = 0; i < 40; i++)
            {
                byte v = (byte)Math.Round(i * 255.0 / 39.0, MidpointRounding.AwayFromZero);
                _palette[p++] = v;
                _palette[p++] = v;
                _palette[p++] = v;
            }
        }

        public void AddFrame(Bitmap frame, int delayCentiseconds)
        {
            if (_disposed) throw new ObjectDisposedException("GifEncoder");
            if (frame == null) throw new ObjectDisposedException("Bitmap", "帧位图已释放，无法写入帧");
            if (_finished) throw new InvalidOperationException("已调用 Finish，不能再追加帧");

            int w, h;
            try { w = frame.Width; h = frame.Height; }
            catch { throw new ObjectDisposedException("Bitmap", "帧位图已释放，无法写入帧"); }
            if (w != _width || h != _height)
                throw new ArgumentException("帧尺寸与 GIF 编码器不一致", "frame");

            byte[] indices = Quantize(frame);      // 先量化，异常时内部状态不变
            if (_pending != null) WritePendingFrame();
            _pending = indices;
            _pendingDelay = delayCentiseconds < 2 ? 2 : delayCentiseconds;
        }

        // 静止帧：只延长挂起帧延迟，不写入新帧
        public void ExtendPending(int extraCentiseconds)
        {
            if (_disposed || _pending == null || extraCentiseconds <= 0) return;
            _pendingDelay += extraCentiseconds;
        }

        public void Finish()
        {
            if (_disposed || _finished) return;
            _finished = true;
            EnsureHeader();
            if (_pending != null) WritePendingFrame();
            _out.WriteByte(0x3B);
        }

        public void Save(string path)
        {
            if (_disposed) throw new ObjectDisposedException("GifEncoder");
            if (!_finished && _pending == null) throw new InvalidOperationException("尚未写入任何帧，无法保存 GIF");
            if (!_finished) Finish();
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
                {
                    fs.Write(_out.GetBuffer(), 0, (int)_out.Length);
                }
            }
            catch (Exception ex)
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { }
                throw new IOException("GIF 文件写入失败：" + ex.Message, ex);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _pending = null;
            try { _out.Dispose(); } catch { }
        }

        // ---------------- 文件结构 ----------------
        private void EnsureHeader()
        {
            if (_headerWritten) return;
            _headerWritten = true;
            Write(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 });   // GIF89a
            WriteUShort(_width);
            WriteUShort(_height);
            _out.WriteByte(0xF7);   // 有 GCT、8 位色分辨率、未排序、GCT 256 项
            _out.WriteByte(0x00);   // 背景索引
            _out.WriteByte(0x00);   // 像素比
            Write(_palette);
            // NETSCAPE2.0 循环扩展
            Write(new byte[] { 0x21, 0xFF, 0x0B });
            Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
            _out.WriteByte(0x03);
            _out.WriteByte(0x01);
            WriteUShort(_loopCount);
            _out.WriteByte(0x00);
        }

        private void WritePendingFrame()
        {
            EnsureHeader();
            // GCE：disposal=1、无透明色
            Write(new byte[] { 0x21, 0xF9, 0x04, 0x04 });
            WriteUShort(_pendingDelay);
            _out.WriteByte(0x00);
            _out.WriteByte(0x00);
            // Image Descriptor
            _out.WriteByte(0x2C);
            WriteUShort(0);
            WriteUShort(0);
            WriteUShort(_width);
            WriteUShort(_height);
            _out.WriteByte(0x00);
            // 图像数据：最小码长 8 + LZW 子块
            _out.WriteByte(0x08);
            LzwEncode(_pending, _out);
            _pending = null;
        }

        private void Write(byte[] data) { _out.Write(data, 0, data.Length); }

        private void WriteUShort(int v)
        {
            _out.WriteByte((byte)(v & 0xFF));
            _out.WriteByte((byte)((v >> 8) & 0xFF));
        }

        // ---------------- 量化 ----------------
        private byte[] Quantize(Bitmap frame)
        {
            byte[] indices = new byte[_width * _height];
            BitmapData bd = frame.LockBits(new Rectangle(0, 0, _width, _height),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                byte[] row = new byte[bd.Stride];
                for (int y = 0; y < _height; y++)
                {
                    Marshal.Copy(new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), row, 0, bd.Stride);
                    int o = y * _width;
                    for (int x = 0, s = 0; x < _width; x++, s += 4)
                    {
                        int b = row[s], g = row[s + 1], r = row[s + 2];
                        int max = r > g ? (r > b ? r : b) : (g > b ? g : b);
                        int min = r < g ? (r < b ? r : b) : (g < b ? g : b);
                        if (max - min <= 12)
                        {
                            int luma = (r * 299 + g * 587 + b * 114) / 1000;
                            int gi = (int)Math.Round(luma * 39.0 / 255.0, MidpointRounding.AwayFromZero);
                            if (gi < 0) gi = 0; else if (gi > 39) gi = 39;
                            indices[o + x] = (byte)(216 + gi);
                        }
                        else
                        {
                            indices[o + x] = (byte)((r * 5 / 255) * 36 + (g * 5 / 255) * 6 + (b * 5 / 255));
                        }
                    }
                }
            }
            finally { frame.UnlockBits(bd); }
            return indices;
        }

        // ---------------- LZW ----------------
        private static void LzwEncode(byte[] pixels, Stream dst)
        {
            const int clearCode = 256, eoiCode = 257;
            int codeSize = 9, next = 258;
            int[] keys = new int[TableSize];
            int[] vals = new int[TableSize];

            LzwBlockWriter bw = new LzwBlockWriter(dst);
            bw.Write(clearCode, codeSize);
            if (pixels.Length == 0)
            {
                bw.Write(eoiCode, codeSize);
                bw.Close();
                return;
            }

            int prefix = pixels[0];
            for (int i = 1; i < pixels.Length; i++)
            {
                int c = pixels[i];
                int key = (prefix << 8) | c;
                int h = (int)(((uint)key * 2654435761u) >> 19) & (TableSize - 1);
                int found = -1;
                while (keys[h] != 0)
                {
                    if (keys[h] == key + 1) { found = vals[h] - 1; break; }
                    h = (h + 1) & (TableSize - 1);
                }
                if (found >= 0) { prefix = found; continue; }

                bw.Write(prefix, codeSize);
                // 码长增长必须晚于本次写入（与解码器建表的滞后一拍对齐）
                if (next > (1 << codeSize) - 1 && codeSize < 12) codeSize++;
                if (next < 4096)
                {
                    keys[h] = key + 1;
                    vals[h] = next + 1;      // 0 保留为「空槽」
                    next++;
                }
                else
                {
                    bw.Write(clearCode, codeSize);
                    Array.Clear(keys, 0, TableSize);
                    next = 258;
                    codeSize = 9;
                }
                prefix = c;
            }
            bw.Write(prefix, codeSize);
            bw.Write(eoiCode, codeSize);
            bw.Close();
        }

        // LSB first 打包，每 255 字节封一子块，结束写 0x00
        private sealed class LzwBlockWriter
        {
            private readonly Stream _dst;
            private readonly byte[] _block = new byte[255];
            private int _blockLen;
            private int _bitBuf;
            private int _bitCount;

            public LzwBlockWriter(Stream dst) { _dst = dst; }

            public void Write(int code, int bits)
            {
                _bitBuf |= code << _bitCount;
                _bitCount += bits;
                while (_bitCount >= 8)
                {
                    Emit((byte)(_bitBuf & 0xFF));
                    _bitBuf >>= 8;
                    _bitCount -= 8;
                }
            }

            public void Close()
            {
                if (_bitCount > 0)
                {
                    Emit((byte)(_bitBuf & 0xFF));
                    _bitBuf = 0;
                    _bitCount = 0;
                }
                FlushBlock();
                _dst.WriteByte(0x00);
            }

            private void Emit(byte b)
            {
                _block[_blockLen++] = b;
                if (_blockLen == 255) FlushBlock();
            }

            private void FlushBlock()
            {
                if (_blockLen == 0) return;
                _dst.WriteByte((byte)_blockLen);
                _dst.Write(_block, 0, _blockLen);
                _blockLen = 0;
            }
        }
    }
}
