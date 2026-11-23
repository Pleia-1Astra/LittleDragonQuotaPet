using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace QuotaPet {
 // Indexed compressed frame bank; reads only the small frame table on open and streams
 // compact chunks on demand into a reusable per-thread buffer, avoiding 20-32MB LOH arrays.
 public sealed class PetAnimationBank {
  readonly string _path;
  readonly long _fileLength;
  readonly bool _isQpa2;
  readonly long[] _offsets;
  readonly int[] _lengths;
  // One reusable read window & inflater per thread: Decode may run on the UI thread
  // (fallback) and on the prefetch worker, and frames are decoded into caller buffers.
  [ThreadStatic] static FrameSlice _slice;
  [ThreadStatic] static ThreadChunk _chunk;
  [ThreadStatic] static FastInflater _inflater;
  [ThreadStatic] static byte[] _alphaScratch;
  [ThreadStatic] static byte[] _rgbScratch;
  const int ChunkTargetBytes = 512 * 1024;
  const int ChunkMaxFrames = 32;
  public readonly int Width, Height, Fps, Count;
  public double Duration { get { return (double)Count / Fps; } }
  public long CompressedBytes { get { return _fileLength; } }

  public PetAnimationBank(string path) {
   var info = new FileInfo(path);
   if (info.Length < 20 || info.Length > 80 * 1024 * 1024) throw new InvalidDataException("Invalid animation size");
   _path = info.FullName;
   _fileLength = info.Length;
   using (var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096))
   using (var reader = new BinaryReader(stream)) {
    string magic = Encoding.ASCII.GetString(reader.ReadBytes(4));
    if (magic != "QPA1" && magic != "QPA2") throw new InvalidDataException("Invalid animation header");
    _isQpa2 = magic == "QPA2";
    Width = reader.ReadInt32(); Height = reader.ReadInt32(); Fps = reader.ReadInt32(); Count = reader.ReadInt32();
    if (Width != 240 || Height != 300 || Fps != 60 || Count < 1 || Count > 1200 || 20 + Count * 12 > _fileLength)
     throw new InvalidDataException("Invalid animation metadata");
    _offsets = new long[Count]; _lengths = new int[Count];
    long end = 20 + Count * 12;
    for (int i = 0; i < Count; i++) {
     long o = reader.ReadInt64(); int len = reader.ReadInt32();
     if (o < end || len <= 0 || len > Width * Height * 4 + 1024 || o + len > _fileLength)
      throw new InvalidDataException("Invalid frame range");
     _offsets[i] = o; _lengths[i] = len; end = o + len;
    }
   }
  }

  internal static void ReleaseThreadScratch() {
   if (_chunk != null) _chunk.Release();
   if (_slice != null) _slice.Reset(null, 0, 0);
   _alphaScratch = null;
   _rgbScratch = null;
  }

  public void Decode(int index, byte[] pixels) {
   if (index < 0 || index >= Count || pixels.Length != Width * Height * 4) throw new ArgumentOutOfRangeException("index");
   var slice = _slice; if (slice == null) { slice = new FrameSlice(); _slice = slice; }
   var chunk = _chunk; if (chunk == null) { chunk = new ThreadChunk(); _chunk = chunk; }
   var inflater = _inflater; if (inflater == null) { inflater = new FastInflater(); _inflater = inflater; }
   int start, length;
   byte[] data = chunk.GetFrame(this, index, out start, out length);
   slice.Reset(data, start, length);
   try {
    if (!_isQpa2) {
     inflater.InflateExact(data, start, length, pixels, pixels.Length);
    } else {
     DecodeQpa2(data, start, length, pixels, slice, inflater);
    }
   } finally {
    // The per-thread reader must not keep any packed buffer reference alive after decoding.
    slice.Reset(null, 0, 0);
   }
  }

  void DecodeQpa2(byte[] data, int start, int length, byte[] pixels, FrameSlice slice, FastInflater inflater) {
   if (length < 16) throw new InvalidDataException("Truncated QPA2 frame header");
   int x = data[start] | (data[start + 1] << 8);
   int y = data[start + 2] | (data[start + 3] << 8);
   int cw = data[start + 4] | (data[start + 5] << 8);
   int ch = data[start + 6] | (data[start + 7] << 8);
   int jpgLen = BitConverter.ToInt32(data, start + 8);
   int alphaLen = BitConverter.ToInt32(data, start + 12);
   if (x < 0 || y < 0 || cw < 0 || ch < 0 || x + cw > Width || y + ch > Height || jpgLen < 0 || alphaLen < 0 || 16 + jpgLen + alphaLen != length)
    throw new InvalidDataException("Invalid QPA2 frame bounds");
   Array.Clear(pixels, 0, pixels.Length);
   if (cw == 0 || ch == 0) return;
   if (jpgLen == 0 || alphaLen == 0) throw new InvalidDataException("Missing QPA2 channel payload");

   int alphaCount = cw * ch;
   byte[] alpha = _alphaScratch;
   if (alpha == null || alpha.Length < alphaCount) { alpha = new byte[Width * Height]; _alphaScratch = alpha; }
   inflater.InflateExact(data, start + 16 + jpgLen, alphaLen, alpha, alphaCount);

   // Decode JPEG RGB via Windows Imaging Component (WIC) using the reusable FrameSlice stream.
   slice.Reset(data, start + 16, jpgLen);
   BitmapFrame frame;
   try {
    var decoder = new JpegBitmapDecoder(slice, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
    if (decoder.Frames.Count == 0) throw new InvalidDataException("Empty JPEG frame");
    frame = decoder.Frames[0];
   } catch (Exception ex) {
    if (ex is InvalidDataException) throw;
    throw new InvalidDataException("Corrupt QPA2 JPEG payload", ex);
   }
   if (frame.PixelWidth != cw || frame.PixelHeight != ch) throw new InvalidDataException("QPA2 JPEG dimension mismatch");

   int bpp = (frame.Format.BitsPerPixel + 7) / 8;
   if (bpp != 3 && bpp != 4 && bpp != 1) throw new InvalidDataException("Unsupported QPA2 JPEG pixel format");
   int rgbStride = cw * bpp;
   int rgbNeeded = rgbStride * ch;
   byte[] rgb = _rgbScratch;
   if (rgb == null || rgb.Length < rgbNeeded) { rgb = new byte[Width * Height * 4]; _rgbScratch = rgb; }
   frame.CopyPixels(rgb, rgbStride, 0);
   bool swapRB = frame.Format == PixelFormats.Rgb24;
   bool isGray = bpp == 1;

   int dstStride = Width * 4;
   int aIdx = 0;
   for (int row = 0; row < ch; row++) {
    byte prevA = 0;
    int dst = (y + row) * dstStride + x * 4;
    int src = row * rgbStride;
    for (int col = 0; col < cw; col++) {
     byte a = (byte)(prevA + alpha[aIdx++]);
     prevA = a;
     if (a != 0) {
      if (isGray) {
       byte g = rgb[src];
       pixels[dst] = g; pixels[dst + 1] = g; pixels[dst + 2] = g; pixels[dst + 3] = a;
      } else if (swapRB) {
       pixels[dst] = rgb[src + 2]; pixels[dst + 1] = rgb[src + 1]; pixels[dst + 2] = rgb[src]; pixels[dst + 3] = a;
      } else {
       pixels[dst] = rgb[src]; pixels[dst + 1] = rgb[src + 1]; pixels[dst + 2] = rgb[src + 2]; pixels[dst + 3] = a;
      }
     }
     dst += 4;
     src += bpp;
    }
   }
  }

  public int At(double elapsed) { return ((int)(Math.Max(0, elapsed) * Fps)) % Count; }

  // Reusable per-thread contiguous frame window: opens the QPA file once per ~8 frames,
  // reads a compact contiguous span (~512KB), and closes the handle immediately so files
  // are never locked and no multi-megabyte clip arrays are ever allocated on the LOH.
  sealed class ThreadChunk {
   string _bankPath;
   long _bankLength;
   long _baseOffset;
   int _validBytes;
   byte[] _buffer;

   public void Release() {
    _bankPath = null; _bankLength = 0; _baseOffset = 0; _validBytes = 0; _buffer = null;
   }

   public byte[] GetFrame(PetAnimationBank bank, int index, out int start, out int length) {
    long offset = bank._offsets[index];
    length = bank._lengths[index];
    if (_buffer != null && _bankLength == bank._fileLength && String.Equals(_bankPath, bank._path, StringComparison.OrdinalIgnoreCase)) {
     long rel = offset - _baseOffset;
     if (rel >= 0 && rel + length <= _validBytes) {
      start = (int)rel;
      return _buffer;
     }
    }
    int last = index;
    long spanEnd = offset + length;
    int maxIndex = Math.Min(bank.Count - 1, index + ChunkMaxFrames - 1);
    while (last < maxIndex) {
     long nextEnd = bank._offsets[last + 1] + bank._lengths[last + 1];
     if (nextEnd - offset > ChunkTargetBytes) break;
     spanEnd = nextEnd;
     last++;
    }
    int toRead = (int)(spanEnd - offset);
    if (_buffer == null || _buffer.Length < toRead) {
     int alloc = Math.Max(ChunkTargetBytes, toRead);
     _buffer = new byte[alloc];
    }
    using (var fs = new FileStream(bank._path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1)) {
     if (fs.Seek(offset, SeekOrigin.Begin) != offset) throw new InvalidDataException("Truncated animation file");
     int read = 0;
     while (read < toRead) {
      int got = fs.Read(_buffer, read, toRead - read);
      if (got <= 0) throw new InvalidDataException("Truncated animation frame");
      read += got;
     }
    }
    _bankPath = bank._path;
    _bankLength = bank._fileLength;
    _baseOffset = offset;
    _validBytes = toRead;
    start = 0;
    return _buffer;
   }
  }

  // Zero-allocation reusable RFC 1951 raw DEFLATE decoder.
  // Reuses fixed lookup tables per thread and decodes directly into the destination pixel
  // buffer (whose 288KB size covers the entire 32KB LZ77 sliding window without extra copies).
  sealed class FastInflater {
   const int RootBits = 9;
   const int RootMask = (1 << RootBits) - 1;
   const int TableShift = 16;
   const int SubTableFlag = 1 << 30;

   static readonly int[] Order = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };
   static readonly int[] LenBase = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258 };
   static readonly int[] LenExtra = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0 };
   static readonly int[] DistBase = { 1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577 };
   static readonly int[] DistExtra = { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13 };
   static readonly int[] FixedLitTable;
   static readonly int[] FixedDistTable;

   readonly int[] _codeLenLengths = new int[19];
   readonly int[] _codeLenTable = new int[128];
   readonly int[] _lengths = new int[288 + 32];
   readonly int[] _litTable = new int[2048];
   readonly int[] _distTable = new int[1024];
   readonly int[] _blCount = new int[16];
   readonly int[] _nextCode = new int[16];
   readonly int[] _offsets = new int[16];
   readonly int[] _sorted = new int[288];

   static FastInflater() {
    var fl = new int[288];
    for (int i = 0; i <= 143; i++) fl[i] = 8;
    for (int i = 144; i <= 255; i++) fl[i] = 9;
    for (int i = 256; i <= 279; i++) fl[i] = 7;
    for (int i = 280; i <= 287; i++) fl[i] = 8;
    var fd = new int[32];
    for (int i = 0; i < 32; i++) fd[i] = 5;
    FixedLitTable = new int[512];
    FixedDistTable = new int[512];
    var blCount = new int[16];
    var nextCode = new int[16];
    var offsets = new int[16];
    var sorted = new int[288];
    BuildTable(fl, 0, 288, RootBits, FixedLitTable, blCount, nextCode, offsets, sorted, false);
    BuildTable(fd, 0, 32, RootBits, FixedDistTable, blCount, nextCode, offsets, sorted, true);
   }

   public void InflateExact(byte[] input, int start, int length, byte[] output, int expectedLength) {
    int pos = start, end = start + length;
    ulong bitBuf = 0;
    int bitCount = 0;
    int outPos = 0, outLen = expectedLength;

    while (true) {
     while (bitCount < 3) {
      if (pos >= end) throw new InvalidDataException("Truncated animation frame");
      bitBuf |= ((ulong)input[pos++]) << bitCount;
      bitCount += 8;
     }
     int bfinal = (int)(bitBuf & 1);
     int btype = (int)((bitBuf >> 1) & 3);
     bitBuf >>= 3; bitCount -= 3;

     if (btype == 0) {
      int drop = bitCount & 7;
      bitBuf >>= drop; bitCount -= drop;
      while (bitCount < 32) {
       if (pos >= end) throw new InvalidDataException("Truncated animation frame");
       bitBuf |= ((ulong)input[pos++]) << bitCount;
       bitCount += 8;
      }
      int len = (int)(bitBuf & 0xFFFF);
      int nlen = (int)((bitBuf >> 16) & 0xFFFF);
      bitBuf >>= 32; bitCount -= 32;
      if ((len ^ 0xFFFF) != nlen) throw new InvalidDataException("Invalid stored block length");
      if (outPos + len > outLen) throw new InvalidDataException("Oversized animation frame");
      int availBuffered = bitCount >> 3;
      while (len > 0 && availBuffered > 0) {
       output[outPos++] = (byte)(bitBuf & 0xFF);
       bitBuf >>= 8; bitCount -= 8; availBuffered--; len--;
      }
      if (pos + len > end) throw new InvalidDataException("Truncated animation frame");
      if (len > 0) {
       Buffer.BlockCopy(input, pos, output, outPos, len);
       pos += len; outPos += len;
      }
     } else if (btype == 1 || btype == 2) {
      int[] litTable, distTable;
      if (btype == 1) {
       litTable = FixedLitTable;
       distTable = FixedDistTable;
      } else {
       while (bitCount < 14) {
        if (pos >= end) throw new InvalidDataException("Truncated animation frame");
        bitBuf |= ((ulong)input[pos++]) << bitCount;
        bitCount += 8;
       }
       int hlit = (int)(bitBuf & 31) + 257;
       int hdist = (int)((bitBuf >> 5) & 31) + 1;
       int hclen = (int)((bitBuf >> 10) & 15) + 4;
       bitBuf >>= 14; bitCount -= 14;
       if (hlit > 286 || hdist > 30) throw new InvalidDataException("Invalid Huffman header");

       Array.Clear(_codeLenLengths, 0, 19);
       for (int i = 0; i < hclen; i++) {
        if (bitCount < 3) {
         if (pos >= end) throw new InvalidDataException("Truncated animation frame");
         bitBuf |= ((ulong)input[pos++]) << bitCount;
         bitCount += 8;
        }
        _codeLenLengths[Order[i]] = (int)(bitBuf & 7);
        bitBuf >>= 3; bitCount -= 3;
       }
       BuildTable(_codeLenLengths, 0, 19, 7, _codeLenTable, _blCount, _nextCode, _offsets, _sorted, false);

       int total = hlit + hdist;
       int idx = 0;
       while (idx < total) {
        while (bitCount < 7 && pos < end) {
         bitBuf |= ((ulong)input[pos++]) << bitCount;
         bitCount += 8;
        }
        int entry = _codeLenTable[(int)(bitBuf & 127)];
        int bits = entry >> TableShift;
        if (bits == 0 || bits > bitCount) throw new InvalidDataException("Invalid code-length symbol");
        int sym = entry & 0xFFFF;
        bitBuf >>= bits; bitCount -= bits;
        if (sym < 16) {
         _lengths[idx++] = sym;
        } else {
         int repBits, repBase, repVal;
         if (sym == 16) {
          if (idx == 0) throw new InvalidDataException("Invalid repeat code");
          repBits = 2; repBase = 3; repVal = _lengths[idx - 1];
         } else if (sym == 17) {
          repBits = 3; repBase = 3; repVal = 0;
         } else {
          repBits = 7; repBase = 11; repVal = 0;
         }
         if (bitCount < repBits) {
          if (pos >= end) throw new InvalidDataException("Truncated animation frame");
          bitBuf |= ((ulong)input[pos++]) << bitCount;
          bitCount += 8;
         }
         int rep = repBase + (int)(bitBuf & ((1UL << repBits) - 1));
         bitBuf >>= repBits; bitCount -= repBits;
         if (idx + rep > total) throw new InvalidDataException("Invalid code-length repeat");
         for (int r = 0; r < rep; r++) _lengths[idx++] = repVal;
        }
       }
       if (_lengths[256] == 0) throw new InvalidDataException("Missing end-of-block symbol");
       BuildTable(_lengths, 0, hlit, RootBits, _litTable, _blCount, _nextCode, _offsets, _sorted, false);
       BuildTable(_lengths, hlit, hdist, RootBits, _distTable, _blCount, _nextCode, _offsets, _sorted, true);
       litTable = _litTable;
       distTable = _distTable;
      }

      // Main symbol decode loop.
      while (true) {
       if (bitCount < 15) {
        while (bitCount <= 56 && pos < end) {
         bitBuf |= ((ulong)input[pos++]) << bitCount;
         bitCount += 8;
        }
       }
       int entry = litTable[(int)(bitBuf & RootMask)];
       int bits, sym;
       if ((entry & SubTableFlag) == 0) {
        bits = entry >> TableShift;
        sym = entry & 0xFFFF;
       } else {
        int subOffset = entry & 0xFFFF;
        int subMask = (1 << ((entry >> TableShift) & 0xFF)) - 1;
        entry = litTable[subOffset + (int)((bitBuf >> RootBits) & (ulong)subMask)];
        bits = (entry >> TableShift) + RootBits;
        sym = entry & 0xFFFF;
       }
       if (bits == 0 || bits > bitCount) throw new InvalidDataException("Invalid literal/length code");
       bitBuf >>= bits; bitCount -= bits;

       if (sym < 256) {
        if (outPos >= outLen) throw new InvalidDataException("Oversized animation frame");
        output[outPos++] = (byte)sym;
        continue;
       }
       if (sym == 256) break;

       int lenIdx = sym - 257;
       if (lenIdx >= 29) throw new InvalidDataException("Invalid length symbol");
       int extra = LenExtra[lenIdx];
       if (extra > 0) {
        if (bitCount < extra) {
         if (pos >= end) throw new InvalidDataException("Truncated animation frame");
         bitBuf |= ((ulong)input[pos++]) << bitCount;
         bitCount += 8;
        }
       }
       int copyLen = LenBase[lenIdx] + (extra > 0 ? (int)(bitBuf & ((1UL << extra) - 1)) : 0);
       bitBuf >>= extra; bitCount -= extra;

       if (bitCount < 15) {
        while (bitCount <= 56 && pos < end) {
         bitBuf |= ((ulong)input[pos++]) << bitCount;
         bitCount += 8;
        }
       }
       int dEntry = distTable[(int)(bitBuf & RootMask)];
       int dBits, dSym;
       if ((dEntry & SubTableFlag) == 0) {
        dBits = dEntry >> TableShift;
        dSym = dEntry & 0xFFFF;
       } else {
        int subOffset = dEntry & 0xFFFF;
        int subMask = (1 << ((dEntry >> TableShift) & 0xFF)) - 1;
        dEntry = distTable[subOffset + (int)((bitBuf >> RootBits) & (ulong)subMask)];
        dBits = (dEntry >> TableShift) + RootBits;
        dSym = dEntry & 0xFFFF;
       }
       if (dBits == 0 || dBits > bitCount || dSym >= 30) throw new InvalidDataException("Invalid distance code");
       bitBuf >>= dBits; bitCount -= dBits;

       int dExtra = DistExtra[dSym];
       if (dExtra > 0) {
        while (bitCount < dExtra) {
         if (pos >= end) throw new InvalidDataException("Truncated animation frame");
         bitBuf |= ((ulong)input[pos++]) << bitCount;
         bitCount += 8;
        }
       }
       int dist = DistBase[dSym] + (dExtra > 0 ? (int)(bitBuf & ((1UL << dExtra) - 1)) : 0);
       bitBuf >>= dExtra; bitCount -= dExtra;

       if (dist > outPos) throw new InvalidDataException("Invalid back-reference distance");
       if (outPos + copyLen > outLen) throw new InvalidDataException("Oversized animation frame");

       int src = outPos - dist;
       if (dist >= copyLen) {
        Buffer.BlockCopy(output, src, output, outPos, copyLen);
        outPos += copyLen;
       } else if (dist == 1) {
        byte b = output[src];
        int limit = outPos + copyLen;
        while (outPos < limit) output[outPos++] = b;
       } else if (dist == 4) {
        byte b0 = output[src], b1 = output[src + 1], b2 = output[src + 2], b3 = output[src + 3];
        int limit4 = outPos + (copyLen & ~3);
        while (outPos < limit4) {
         output[outPos] = b0; output[outPos + 1] = b1; output[outPos + 2] = b2; output[outPos + 3] = b3;
         outPos += 4;
        }
        int rem = copyLen & 3;
        if (rem > 0) { output[outPos++] = b0; if (rem > 1) { output[outPos++] = b1; if (rem > 2) output[outPos++] = b2; } }
       } else {
        int copied = dist;
        Buffer.BlockCopy(output, src, output, outPos, dist);
        while (copied < copyLen) {
         int step = Math.Min(copied, copyLen - copied);
         Buffer.BlockCopy(output, outPos, output, outPos + copied, step);
         copied += step;
        }
        outPos += copyLen;
       }
      }
     } else {
      throw new InvalidDataException("Invalid DEFLATE block type");
     }

     if (bfinal != 0) break;
    }

    if (outPos != outLen) throw new InvalidDataException("Truncated animation frame");
   }

   static void BuildTable(int[] lengths, int offset, int count, int rootBits, int[] table, int[] blCount, int[] nextCode, int[] offsets, int[] sorted, bool allowEmpty) {
    Array.Clear(blCount, 0, 16);
    int maxLen = 0, used = 0;
    for (int i = 0; i < count; i++) {
     int len = lengths[offset + i];
     if (len < 0 || len > 15) throw new InvalidDataException("Invalid Huffman code length");
     if (len > 0) { blCount[len]++; used++; if (len > maxLen) maxLen = len; }
    }
    int rootSize = 1 << rootBits;
    if (used == 0) {
     if (!allowEmpty) throw new InvalidDataException("Empty Huffman tree");
     Array.Clear(table, 0, rootSize);
     return;
    }
    int left = 1;
    for (int len = 1; len <= 15; len++) {
     left <<= 1;
     left -= blCount[len];
     if (left < 0) throw new InvalidDataException("Oversubscribed Huffman tree");
    }
    // Single-code distance tree (left > 0 with maxLen == 1) is legal per RFC 1951.
    if (left > 0 && !(allowEmpty && maxLen == 1 && used == 1))
     throw new InvalidDataException("Incomplete Huffman tree");

    nextCode[1] = 0;
    for (int len = 1; len < 15; len++) nextCode[len + 1] = (nextCode[len] + blCount[len]) << 1;

    // Sort symbols by code length, preserving symbol order within each length.
    int sum = 0;
    for (int len = 1; len <= maxLen; len++) { offsets[len] = sum; sum += blCount[len]; }
    for (int sym = 0; sym < count; sym++) {
     int len = lengths[offset + sym];
     if (len > 0) sorted[offsets[len]++] = sym;
    }

    Array.Clear(table, 0, rootSize);
    int nextSub = rootSize;
    int symIndex = 0;

    // Fill codes up to rootBits directly into root table.
    int directMax = Math.Min(maxLen, rootBits);
    for (int len = 1; len <= directMax; len++) {
     int code = nextCode[len];
     int n = blCount[len];
     int step = 1 << len;
     for (int i = 0; i < n; i++, code++) {
      int sym = sorted[symIndex++];
      int rev = ReverseBits(code, len);
      int entry = (len << TableShift) | sym;
      for (int idx = rev; idx < rootSize; idx += step) table[idx] = entry;
     }
     nextCode[len] = code;
    }

    if (maxLen <= rootBits) return;

    // Fill codes longer than rootBits into secondary sub-tables.
    int curPrefix = -1;
    int curSubOffset = 0;
    int curSubBits = 0;
    int rootMask = rootSize - 1;
    for (int len = rootBits + 1; len <= maxLen; len++) {
     int code = nextCode[len];
     int n = blCount[len];
     for (int i = 0; i < n; i++, code++) {
      int sym = sorted[symIndex++];
      int rev = ReverseBits(code, len);
      int prefix = rev & rootMask;
      if (prefix != curPrefix) {
       curPrefix = prefix;
       // Find max code length sharing this root prefix.
       int subMax = len;
       int kCode = code + 1;
       int kLen = len;
       int kRem = n - i - 1;
       while (kLen <= maxLen) {
        if (kRem == 0) {
         kLen++;
         if (kLen > maxLen) break;
         kCode = nextCode[kLen];
         kRem = blCount[kLen];
         continue;
        }
        int kPrefix = ReverseBits(kCode, kLen) & rootMask;
        if (kPrefix != prefix) break;
        if (kLen > subMax) subMax = kLen;
        kCode++; kRem--;
       }
       curSubBits = subMax - rootBits;
       int subSize = 1 << curSubBits;
       if (nextSub + subSize > table.Length) throw new InvalidDataException("Huffman table overflow");
       curSubOffset = nextSub;
       nextSub += subSize;
       Array.Clear(table, curSubOffset, subSize);
       table[prefix] = SubTableFlag | (curSubBits << TableShift) | curSubOffset;
      }
      int subLen = len - rootBits;
      int subCode = rev >> rootBits;
      int subStep = 1 << subLen;
      int subLimit = 1 << curSubBits;
      int entry = (subLen << TableShift) | sym;
      for (int j = subCode; j < subLimit; j += subStep) table[curSubOffset + j] = entry;
     }
    }
   }

   static int ReverseBits(int code, int bits) {
    int rev = 0;
    for (int i = 0; i < bits; i++) { rev = (rev << 1) | (code & 1); code >>= 1; }
    return rev;
   }
  }

  // Read-only view of one packed frame, reused per thread. Retained for diagnostic and
  // regression compatibility; Reset(null,0,0) in a finally block drops the buffer reference.
  sealed class FrameSlice : Stream {
   byte[] _data; int _start, _length, _position;
   public void Reset(byte[] data, int start, int length) { _data = data; _start = start; _length = length; _position = 0; }
   public override int Read(byte[] buffer, int offset, int count) {
    if (_data == null) return 0;
    int remaining = _length - _position; if (remaining <= 0) return 0;
    if (count > remaining) count = remaining;
    Buffer.BlockCopy(_data, _start + _position, buffer, offset, count); _position += count; return count;
   }
   public override bool CanRead { get { return true; } }
   public override bool CanSeek { get { return true; } }
   public override bool CanWrite { get { return false; } }
   public override long Length { get { return _length; } }
   public override long Position {
    get { return _position; }
    set {
     if (value < 0 || value > _length) throw new ArgumentOutOfRangeException("value");
     _position = (int)value;
    }
   }
   public override void Flush() { }
   public override long Seek(long offset, SeekOrigin origin) {
    long target = origin == SeekOrigin.Begin ? offset : origin == SeekOrigin.Current ? _position + offset : _length + offset;
    if (target < 0 || target > _length) throw new IOException("Seek out of range");
    _position = (int)target;
    return _position;
   }
   public override void SetLength(long value) { throw new NotSupportedException(); }
   public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
  }
 }

 public sealed class PetAnimationPlayer {
  readonly string _directory;
  readonly Dictionary<string, PetAnimationBank> _cache = new Dictionary<string, PetAnimationBank>();
  readonly LinkedList<string> _order = new LinkedList<string>();
  public const long CacheBudgetBytes = 48L * 1024 * 1024;
  long _loadedBytes;
  volatile int _cacheGeneration;
  readonly HashSet<string> _failed = new HashSet<string>();
  Task<PetAnimationBank> _pending;
  Task _draining;
  string _pendingId;
  int _pendingGeneration;
  string _drawnId;
  int _drawnFrame = -1;
  byte[] _pixels = new byte[240 * 300 * 4];
  byte[] _output = new byte[240 * 300 * 4];
  byte[] _blendFrom;
  bool _bitmapHasPixels;
  readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
  double _blendStarted;
  bool _blending;
  public const double TransitionSeconds = 0.22;
  public double TransitionWeight { get; private set; }
  WriteableBitmap _bitmap;
  public string Error { get; private set; }
  public bool IsSettled { get { return _bitmap != null && !_blending && _pending == null && _draining == null; } }

  // ----- background frame prefetch -----
  public const int MaxPrefetchBuffers = 4;
  // Decode up to 2 frames ahead when idle so occasional display frame skips still hit cache.
  public const int MaxReadyAhead = 2;
  public const int PrefetchIdleExitMilliseconds = 4000;
  sealed class ReadyFrame { public string Id; public int Frame; public int Generation; public byte[] Buffer; }
  readonly object _prefetchGate = new object();
  readonly List<ReadyFrame> _ready = new List<ReadyFrame>(MaxPrefetchBuffers);
  readonly Stack<byte[]> _freeBuffers = new Stack<byte[]>();
  int _prefetchBuffers;
  Thread _prefetchThread;
  string _requestId;
  PetAnimationBank _requestBank;
  int _requestFrame;
  int _requestGeneration;
  int _requestSerial;
  int _servedSerial;
  long _prefetchHits, _inlineDecodes, _drawCount, _drawTicks, _prefetchDropped;
  volatile bool _prefetchEnabled = true;
  public bool PrefetchEnabled { get { return _prefetchEnabled; } set { _prefetchEnabled = value; } }
  public long PrefetchHits { get { return Interlocked.Read(ref _prefetchHits); } }
  public long InlineDecodes { get { return Interlocked.Read(ref _inlineDecodes); } }
  public long DrawCount { get { return Interlocked.Read(ref _drawCount); } }
  public double AverageDrawMilliseconds {
   get { long n = Interlocked.Read(ref _drawCount); if (n <= 0) return 0; return Interlocked.Read(ref _drawTicks) * 1000.0 / (double)n / Stopwatch.Frequency; }
  }
  public int PrefetchBufferCount { get { lock (_prefetchGate) return _prefetchBuffers; } }
  public int ReadyFrameCount { get { lock (_prefetchGate) return _ready.Count; } }
  public long PrefetchDropped { get { return Interlocked.Read(ref _prefetchDropped); } }
  public bool DiagnosticsEnabled { get; set; }
  public string LastMiss { get; private set; }
  public string ReadySummary {
   get {
    lock (_prefetchGate) {
     var text = new StringBuilder();
     for (int i = 0; i < _ready.Count; i++) { if (text.Length > 0) text.Append('|'); text.Append(_ready[i].Id).Append('#').Append(_ready[i].Frame); }
     return text.Length == 0 ? "empty" : text.ToString();
    }
   }
  }
  public bool PrefetchRunning { get { lock (_prefetchGate) return _prefetchThread != null; } }
  public int LoadedCount { get { return _cache.Count; } }
  public long LoadedBytes { get { return _loadedBytes; } }
  public bool IsUnavailable(string id) { return _failed.Contains(id); }

  void RemoveCached(string id) { PetAnimationBank bank; if (_cache.TryGetValue(id, out bank)) { _loadedBytes -= bank.CompressedBytes; _cache.Remove(id); _order.Remove(id); } }
  void TouchCached(string id) {
   if (_order.Last != null && _order.Last.Value == id) return;
   _order.Remove(id); _order.AddLast(id);
  }
  void EnforceBudget(string keep) {
   while (_cache.Count > 2 || _loadedBytes > CacheBudgetBytes) {
    var node = _order.First; while (node != null && node.Value == keep) node = node.Next;
    if (node == null) break; RemoveCached(node.Value);
   }
  }

  // All player/cache methods run on the UI thread. Clear cold clip metadata, prefetch
  // buffers and scratch buffers while retaining the current bitmap so show/hide never flashes.
  public void TrimCache() {
   _cacheGeneration++;
   _cache.Clear(); _order.Clear(); _loadedBytes = 0;
   _blendFrom = null;
   PetAnimationBank.ReleaseThreadScratch();
   lock (_prefetchGate) {
    _ready.Clear();
    _freeBuffers.Clear();
    _prefetchBuffers = 0;
    _servedSerial = _requestSerial; _requestBank = null; _requestId = null;
   }
   if (_pending != null) {
    _draining = _pending.ContinueWith(t => { var observed = t.Exception; }, TaskContinuationOptions.ExecuteSynchronously);
    _pending = null; _pendingId = null;
   }
  }

  public int DisplayedFrame { get { return _drawnFrame; } }
  public string DisplayedClip { get { return _drawnId; } }
  public PetAnimationPlayer(string directory) { _directory = directory; }
  public BitmapSource Draw(string id, double elapsed, int gazeFrame, bool reduced) { return DrawAt(id, elapsed, gazeFrame, reduced, _clock.Elapsed.TotalSeconds); }

  public BitmapSource DrawAt(string id, double elapsed, int gazeFrame, bool reduced, double now) {
   long started = Stopwatch.GetTimestamp();
   var result = DrawCore(id, elapsed, gazeFrame, reduced, now);
   Interlocked.Increment(ref _drawCount);
   Interlocked.Add(ref _drawTicks, Stopwatch.GetTimestamp() - started);
   return result;
  }

  BitmapSource DrawCore(string id, double elapsed, int gazeFrame, bool reduced, double now) {
   if (_draining != null) { if (!_draining.IsCompleted) return _bitmap; _draining = null; }
   if (_pending != null && _pending.IsCompleted) {
    var completed = _pending; string completedId = _pendingId;
    _pending = null; _pendingId = null;
    if (_pendingGeneration == _cacheGeneration) {
     if (completed.Status == TaskStatus.RanToCompletion) {
      RemoveCached(completedId); _cache[completedId] = completed.Result; _loadedBytes += completed.Result.CompressedBytes; TouchCached(completedId);
      EnforceBudget(_cache.ContainsKey(id) ? id : completedId);
     } else { var observed = completed.Exception; _failed.Add(completedId); Error = "动作素材加载失败，已回退基础形象。"; }
    } else { var observed = completed.Exception; }
   }
   if (_failed.Contains(id)) return _bitmap;
   PetAnimationBank clip;
   if (!_cache.TryGetValue(id, out clip)) {
    if (_pending == null && !_failed.Contains(id)) {
     string path = Path.Combine(_directory, id + ".qpa");
     if (File.Exists(path)) {
      if (new FileInfo(path).Length > CacheBudgetBytes) { _failed.Add(id); Error = "动作素材超过缓存预算，已保留上一帧。"; return _bitmap; }
      _pendingId = id; _pendingGeneration = _cacheGeneration;
      _pending = Task.Run(() => new PetAnimationBank(path));
      _pending.ContinueWith(t => { var observed = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
     } else _failed.Add(id);
    }
    return _bitmap;
   }
   TouchCached(id);
   int frame = gazeFrame >= 0 ? Math.Max(0, Math.Min(clip.Count - 1, gazeFrame)) : reduced ? 0 : clip.At(elapsed);
   bool changed = _drawnId != id;
   if (!changed && _drawnFrame == frame && !_blending) return _bitmap;
   bool wasBlending = _blending;
   if (reduced) _blending = false;
   bool forceRedraw = wasBlending && !_blending;
   if (changed && _bitmap != null && !reduced) {
    if (_blendFrom == null || _blendFrom.Length != _output.Length) _blendFrom = new byte[_output.Length];
    Buffer.BlockCopy(_output, 0, _blendFrom, 0, _output.Length); _blendStarted = now; _blending = true;
   }
   bool needDecode = forceRedraw || changed || _drawnFrame != frame;
   if (needDecode) {
    if (!FillFrame(clip, id, frame)) return _bitmap;
   }
   double linear = _blending ? Math.Max(0, Math.Min(1, (now - _blendStarted) / TransitionSeconds)) : 1;
   TransitionWeight = linear * linear * (3 - 2 * linear);
   byte[] previousDisplay = _output;
   bool swapped = false;
   if (_blending) {
    if (linear < 1) BlendPixels(_blendFrom, _pixels, _output, TransitionWeight);
    else { PublishDecoded(); swapped = true; _blending = false; }
   } else if (needDecode) { PublishDecoded(); swapped = true; }
   PresentBitmap(clip.Width, clip.Height, swapped ? previousDisplay : null);
   _drawnId = id; _drawnFrame = frame;
   if (_prefetchEnabled && !reduced && gazeFrame < 0) RequestPrefetch(clip, id, (frame + 1) % clip.Count);
   return _bitmap;
  }

  void PresentBitmap(int width, int height, byte[] previous) {
   int stride = width * 4;
   if (_bitmap == null) {
    _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
    _bitmapHasPixels = false;
   }
   int minY = 0, maxY = height - 1;
   if (_bitmapHasPixels && previous != null && previous.Length == _output.Length) {
    minY = height; maxY = -1;
    for (int y = 0; y < height; y++) {
     int rowStart = y * stride;
     if (!RowsEqual(previous, _output, rowStart, stride)) { minY = y; break; }
    }
    if (minY >= height) return; // Identical frame pixels: skip GPU/DWM upload completely.
    for (int y = height - 1; y >= minY; y--) {
     int rowStart = y * stride;
     if (!RowsEqual(previous, _output, rowStart, stride)) { maxY = y; break; }
    }
   }
   int dirtyRows = maxY - minY + 1;
   int byteOffset = minY * stride;
   int byteCount = dirtyRows * stride;
   _bitmap.Lock();
   try {
    IntPtr dst = IntPtr.Add(_bitmap.BackBuffer, byteOffset);
    Marshal.Copy(_output, byteOffset, dst, byteCount);
    _bitmap.AddDirtyRect(new Int32Rect(0, minY, width, dirtyRows));
    _bitmapHasPixels = true;
   } finally {
    _bitmap.Unlock();
   }
  }

  static bool RowsEqual(byte[] a, byte[] b, int offset, int length) {
   int end = offset + length;
   int i = offset;
   int end4 = end - 3;
   while (i < end4) {
    if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2] || a[i + 3] != b[i + 3]) return false;
    i += 4;
   }
   while (i < end) { if (a[i] != b[i]) return false; i++; }
   return true;
  }

  void PublishDecoded() { byte[] previous = _output; _output = _pixels; _pixels = previous; }

  // Zero-copy prefetch consumption: swaps the ready buffer with _pixels instead of copying 288KB.
  bool FillFrame(PetAnimationBank clip, string id, int frame) {
   byte[] ready;
   if (_prefetchEnabled) {
    bool found = TryTakeReady(id, frame, clip.Count, out ready);
    if (found && ready.Length != _pixels.Length) { ReturnBuffer(ready); found = false; }
    if (found) {
     byte[] oldScratch = _pixels;
     _pixels = ready;
     ReturnBuffer(oldScratch);
     Interlocked.Increment(ref _prefetchHits);
     return true;
    }
    if (DiagnosticsEnabled) LastMiss = "want=" + id + "#" + frame + " ready=" + ReadySummary;
   }
   try { clip.Decode(frame, _pixels); }
   catch (InvalidDataException) { _failed.Add(id); RemoveCached(id); Error = "动作帧损坏，已保留上一帧。"; return false; }
   Interlocked.Increment(ref _inlineDecodes);
   return true;
  }

  // ----- prefetch plumbing (all state changes under one lock) -----
  void RequestPrefetch(PetAnimationBank clip, string id, int frame) {
   if (!_prefetchEnabled) return;
   lock (_prefetchGate) {
    for (int i = _ready.Count - 1; i >= 0; i--) {
     if (_ready[i].Id == id) continue;
     ReturnBufferLocked(_ready[i].Buffer); _ready.RemoveAt(i);
    }
    if (HasReadyLocked(id, frame)) return;
    if (_requestSerial != _servedSerial && _requestBank == clip && _requestFrame == frame) return;
    _requestId = id; _requestBank = clip; _requestFrame = frame; _requestGeneration = _cacheGeneration; _requestSerial++;
    if (_prefetchThread == null) {
     var worker = new Thread(PrefetchLoop);
     worker.IsBackground = true; worker.Name = "QuotaPetFramePrefetch";
     _prefetchThread = worker; worker.Start();
    } else Monitor.Pulse(_prefetchGate);
   }
  }

  bool HasReadyLocked(string id, int frame) {
   for (int i = 0; i < _ready.Count; i++) if (_ready[i].Id == id && _ready[i].Frame == frame && _ready[i].Generation == _cacheGeneration) return true;
   return false;
  }

  void PrefetchLoop() {
   try {
    while (true) {
     string id; PetAnimationBank bank; int frame; int generation;
     lock (_prefetchGate) {
      while (_requestSerial == _servedSerial) {
       if (!Monitor.Wait(_prefetchGate, PrefetchIdleExitMilliseconds)) {
        if (_requestSerial != _servedSerial) continue;
        if (Object.ReferenceEquals(_prefetchThread, Thread.CurrentThread)) _prefetchThread = null;
        return;
       }
      }
      id = _requestId; bank = _requestBank; frame = _requestFrame; generation = _requestGeneration; _servedSerial = _requestSerial;
      _requestBank = null; _requestId = null;
     }
     if (bank == null) continue;
     DecodePrefetchFrame(id, bank, frame, generation);
    }
   } finally {
    PetAnimationBank.ReleaseThreadScratch();
   }
  }

  bool DecodePrefetchFrame(string id, PetAnimationBank bank, int frame, int generation) {
   int size = bank.Width * bank.Height * 4;
   byte[] buffer = TakeBuffer(size);
   if (buffer == null) buffer = RecycleStaleReady(size, frame, bank.Count);
   if (buffer == null) return false;
   bool decoded;
   try { bank.Decode(frame, buffer); decoded = true; } catch (Exception) { decoded = false; }
   if (!decoded) { ReturnBuffer(buffer); return false; }
   lock (_prefetchGate) {
    if (generation != _cacheGeneration || !_prefetchEnabled || HasReadyLocked(id, frame)) {
     ReturnBufferLocked(buffer); _prefetchDropped++; return false;
    }
    while (_ready.Count >= MaxPrefetchBuffers) { ReturnBufferLocked(_ready[0].Buffer); _ready.RemoveAt(0); _prefetchDropped++; }
    _ready.Add(new ReadyFrame { Id = id, Frame = frame, Generation = generation, Buffer = buffer });
    return true;
   }
  }

  byte[] TakeBuffer(int size) {
   lock (_prefetchGate) {
    while (_freeBuffers.Count > 0) {
     byte[] pooled = _freeBuffers.Pop();
     if (pooled.Length == size) return pooled;
    }
    if (_prefetchBuffers >= MaxPrefetchBuffers) return null;
    _prefetchBuffers++;
    return new byte[size];
   }
  }

  void ReturnBufferLocked(byte[] buffer) { if (buffer != null && _freeBuffers.Count < _prefetchBuffers) _freeBuffers.Push(buffer); }
  void ReturnBuffer(byte[] buffer) { lock (_prefetchGate) ReturnBufferLocked(buffer); }

  byte[] RecycleStaleReady(int size, int requestFrame, int count) {
   lock (_prefetchGate) {
    for (int i = 0; i < _ready.Count; i++) {
     int ahead = count > 1 ? (count + _ready[i].Frame - requestFrame) % count : 0;
     if (ahead > 0 && ahead <= MaxReadyAhead) continue;
     byte[] buffer = _ready[i].Buffer; _ready.RemoveAt(i); _prefetchDropped++;
     if (buffer.Length == size) return buffer;
     i--;
    }
   }
   return null;
  }

  bool TryTakeReady(string id, int frame, int count, out byte[] buffer) {
   buffer = null;
   lock (_prefetchGate) {
    for (int i = 0; i < _ready.Count; i++) {
     ReadyFrame candidate = _ready[i];
     if (candidate.Frame != frame || candidate.Generation != _cacheGeneration || candidate.Id != id) continue;
     buffer = candidate.Buffer; _ready.RemoveAt(i); return true;
    }
    for (int i = _ready.Count - 1; i >= 0; i--) {
     ReadyFrame stale = _ready[i];
     bool useful = false;
     if (stale.Id == id && count > 1) {
      int ahead = (stale.Frame - frame + count) % count;
      useful = ahead > 0 && ahead <= MaxReadyAhead;
     }
     if (useful) continue;
     ReturnBufferLocked(stale.Buffer); _ready.RemoveAt(i); _prefetchDropped++;
    }
   }
   return false;
  }

  // Interpolate premultiplied colors, then restore straight BGRA. Byte-identical to the
  // reference formula while fast-pathing transparent and identical pixels.
  public static void BlendPixels(byte[] from, byte[] to, byte[] output, double weight) {
   if (from.Length != to.Length || output.Length != to.Length || to.Length % 4 != 0) throw new ArgumentException("Invalid pixel buffers");
   double w = Math.Max(0, Math.Min(1, weight)), v = 1 - w;
   if (w <= 0) { Buffer.BlockCopy(from, 0, output, 0, from.Length); return; }
   if (w >= 1) { Buffer.BlockCopy(to, 0, output, 0, to.Length); return; }
   for (int i = 0; i < output.Length; i += 4) {
    byte fa = from[i + 3], ta = to[i + 3];
    if (fa == 0 && ta == 0) {
     output[i] = 0; output[i + 1] = 0; output[i + 2] = 0; output[i + 3] = 0;
     continue;
    }
    byte f0 = from[i], f1 = from[i + 1], f2 = from[i + 2];
    byte t0 = to[i], t1 = to[i + 1], t2 = to[i + 2];
    if (fa == ta && f0 == t0 && f1 == t1 && f2 == t2) {
     output[i] = f0; output[i + 1] = f1; output[i + 2] = f2; output[i + 3] = fa;
     continue;
    }
    double a = fa * v + ta * w;
    if (a <= 0) { output[i + 3] = 0; output[i] = 0; output[i + 1] = 0; output[i + 2] = 0; continue; }
    double invA = 1.0 / a;
    double fv = fa * v, tw = ta * w;
    output[i + 3] = (byte)Math.Round(a);
    output[i] = (byte)Math.Round((f0 * fv + t0 * tw) * invA);
    output[i + 1] = (byte)Math.Round((f1 * fv + t1 * tw) * invA);
    output[i + 2] = (byte)Math.Round((f2 * fv + t2 * tw) * invA);
   }
  }
 }
}
