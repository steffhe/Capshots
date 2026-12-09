using System;
using System.Collections.Generic;
using System.Text;

// Local QR Model 2, version 5-L, byte mode, mask 0. One Reed-Solomon block.
// Fixed version keeps the encoder small and deterministic for our short invite URLs.
// Returns null for unsupported input; copying the invite link always remains available.
public static class InviteQr
{
    public const int Size = 37;
    public const int QuietZone = 4;
    public const int MaxBytes = 106;
    private const int DataWords = 108;
    private const int EccWords = 26;

    // Matrix indexed [row, column], origin top left.
    public static bool[,] Encode(string url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        // URLs are ASCII after escaping. QR byte mode without an ECI is unambiguous for ASCII.
        foreach (char c in url) if (c > 127) return null;
        byte[] input = Encoding.ASCII.GetBytes(url);
        if (input.Length > MaxBytes) return null;
        var bits = new List<bool>(DataWords * 8);
        Append(bits, 4, 4);
        Append(bits, input.Length, 8);
        foreach (byte value in input) Append(bits, value, 8);
        Append(bits, 0, Math.Min(4, DataWords * 8 - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(false);
        for (int pad = 0; bits.Count < DataWords * 8; pad++)
            Append(bits, (pad & 1) == 0 ? 0xEC : 0x11, 8);

        var data = new byte[DataWords];
        for (int i = 0; i < bits.Count; i++)
            if (bits[i]) data[i / 8] |= (byte)(1 << (7 - i % 8));
        var words = new byte[DataWords + EccWords];
        Array.Copy(data, words, DataWords);
        Array.Copy(Parity(data), 0, words, DataWords, EccWords);

        var matrix = new bool[Size, Size];
        var reserved = new bool[Size, Size];
        void Set(int x, int y, bool dark)
        {
            if (x < 0 || y < 0 || x >= Size || y >= Size) return;
            matrix[y, x] = dark;
            reserved[y, x] = true;
        }
        for (int i = 0; i < Size; i++)
        {
            Set(6, i, (i & 1) == 0);
            Set(i, 6, (i & 1) == 0);
        }
        void Finder(int cx, int cy)
        {
            for (int dy = -4; dy <= 4; dy++)
            for (int dx = -4; dx <= 4; dx++)
            {
                int distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                Set(cx + dx, cy + dy, distance != 2 && distance != 4);
            }
        }
        Finder(3, 3);
        Finder(Size - 4, 3);
        Finder(3, Size - 4);
        for (int dy = -2; dy <= 2; dy++)
        for (int dx = -2; dx <= 2; dx++)
            Set(30 + dx, 30 + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);

        // BCH-protected format word for error correction L and mask 0 (including format XOR).
        const int format = 0x77C4;
        bool FormatBit(int i) => ((format >> i) & 1) != 0;
        for (int i = 0; i <= 5; i++) Set(8, i, FormatBit(i));
        Set(8, 7, FormatBit(6));
        Set(8, 8, FormatBit(7));
        Set(7, 8, FormatBit(8));
        for (int i = 9; i < 15; i++) Set(14 - i, 8, FormatBit(i));
        for (int i = 0; i < 8; i++) Set(Size - 1 - i, 8, FormatBit(i));
        for (int i = 8; i < 15; i++) Set(8, Size - 15 + i, FormatBit(i));
        Set(8, Size - 8, true);

        int index = 0;
        for (int right = Size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vertical = 0; vertical < Size; vertical++)
            {
                int y = ((right + 1) & 2) == 0 ? Size - 1 - vertical : vertical;
                for (int side = 0; side < 2; side++)
                {
                    int x = right - side;
                    if (reserved[y, x]) continue;
                    bool bit = index < words.Length * 8 && ((words[index / 8] >> (7 - index % 8)) & 1) != 0;
                    matrix[y, x] = bit ^ (((x + y) & 1) == 0);
                    index++;
                }
            }
        }
        return matrix;
    }

    private static void Append(List<bool> bits, int value, int length)
    {
        for (int i = length - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
    }

    private static byte Multiply(byte a, byte b)
    {
        int value = 0;
        int factor = a;
        for (int i = 0; i < 8; i++)
        {
            if (((b >> i) & 1) != 0) value ^= factor;
            factor <<= 1;
            if ((factor & 0x100) != 0) factor ^= 0x11D;
        }
        return (byte)value;
    }

    private static byte[] Parity(byte[] data)
    {
        var divisor = new byte[EccWords];
        divisor[EccWords - 1] = 1;
        byte root = 1;
        for (int i = 0; i < EccWords; i++)
        {
            for (int j = 0; j < EccWords; j++)
            {
                divisor[j] = Multiply(divisor[j], root);
                if (j + 1 < EccWords) divisor[j] ^= divisor[j + 1];
            }
            root = Multiply(root, 2);
        }
        var remainder = new byte[EccWords];
        foreach (byte value in data)
        {
            byte factor = (byte)(value ^ remainder[0]);
            Array.Copy(remainder, 1, remainder, 0, EccWords - 1);
            remainder[EccWords - 1] = 0;
            for (int i = 0; i < EccWords; i++) remainder[i] ^= Multiply(divisor[i], factor);
        }
        return remainder;
    }
}
