using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Threading;

namespace MediaVault.Views;

public partial class AboutDialog : Window
{
    private const string DonateUrl = "https://pay.cloudtips.ru/p/d640dfcb";
    private readonly DispatcherTimer _copyResetTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    public AboutDialog()
    {
        InitializeComponent();
        QrImage.Source = SimpleQrGenerator.Render(DonateUrl, 6);
        _copyResetTimer.Tick += (_, _) =>
        {
            _copyResetTimer.Stop();
            CopyBtn.Content = "Скопировать ссылку";
        };
    }

    private void OnNavigate(object sender, RequestNavigateEventArgs e)
    {
        OpenUrl(e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    private void OnOpenSite(object sender, RoutedEventArgs e) => OpenUrl(DonateUrl);

    private void OnCopyLink(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(DonateUrl);
            CopyBtn.Content = "Скопировано ✓";
            _copyResetTimer.Stop();
            _copyResetTimer.Start();
        }
        catch { }
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }
}

/// <summary>Компактный генератор QR-кодов (Version 3, 29x29, ECC-L) без сторонних зависимостей.</summary>
internal static class SimpleQrGenerator
{
    private const int Size = 29;
    private const int DataBytes = 55;
    private const int EccBytes = 15;

    public static BitmapSource Render(string text, int scale)
    {
        var matrix = Encode(text);
        var stride = Size * scale;
        var pixels = new byte[stride * stride * 4];

        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                var dark = matrix[y, x] == 1;
                var isFinderEye = (x < 7 && y < 7) || (x >= Size - 7 && y < 7) || (x < 7 && y >= Size - 7);
                byte b = 255, g = 255, r = 255;
                if (dark)
                {
                    if (isFinderEye) { r = 0x7C; g = 0x8C; b = 0xFF; } // Фирменный акцент MediaVault
                    else { r = 0x11; g = 0x11; b = 0x16; }
                }

                for (var dy = 0; dy < scale; dy++)
                {
                    var rowOffset = ((y * scale + dy) * stride + x * scale) * 4;
                    for (var dx = 0; dx < scale; dx++)
                    {
                        var idx = rowOffset + dx * 4;
                        pixels[idx] = b;
                        pixels[idx + 1] = g;
                        pixels[idx + 2] = r;
                        pixels[idx + 3] = 255;
                    }
                }
            }
        }

        var bmp = BitmapSource.Create(stride, stride, 96, 96, PixelFormats.Bgra32, null, pixels, stride * 4);
        bmp.Freeze();
        return bmp;
    }

    private static sbyte[,] Encode(string text)
    {
        var payload = Encoding.UTF8.GetBytes(text);
        var bits = new List<int>(DataBytes * 8);
        AddBits(bits, 0b0100, 4); // Byte mode
        AddBits(bits, payload.Length, 8);
        foreach (var b in payload) AddBits(bits, b, 8);
        AddBits(bits, 0, Math.Min(4, DataBytes * 8 - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(0);

        var codewords = new byte[DataBytes + EccBytes];
        for (var i = 0; i < bits.Count / 8; i++)
        {
            byte val = 0;
            for (var b = 0; b < 8; b++) val = (byte)((val << 1) | bits[i * 8 + b]);
            codewords[i] = val;
        }
        var padIndex = 0;
        for (var i = bits.Count / 8; i < DataBytes; i++)
            codewords[i] = (padIndex++ % 2 == 0) ? (byte)0xEC : (byte)0x11;

        var ecc = ComputeReedSolomon(codewords.AsSpan(0, DataBytes), EccBytes);
        ecc.CopyTo(codewords, DataBytes);

        var bestPenalty = int.MaxValue;
        sbyte[,] bestMatrix = new sbyte[Size, Size];

        for (var mask = 0; mask < 8; mask++)
        {
            var m = BuildMatrix(codewords, mask);
            var penalty = EvaluatePenalty(m);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                bestMatrix = m;
            }
        }
        return bestMatrix;
    }

    private static sbyte[,] BuildMatrix(byte[] codewords, int mask)
    {
        var m = new sbyte[Size, Size];
        var func = new bool[Size, Size];

        PlaceFinder(m, func, 0, 0);
        PlaceFinder(m, func, Size - 7, 0);
        PlaceFinder(m, func, 0, Size - 7);
        PlaceAlignment(m, func, 22, 22);

        for (var i = 8; i < Size - 8; i++)
        {
            var v = (sbyte)(i % 2 == 0 ? 1 : 0);
            m[6, i] = v; func[6, i] = true;
            m[i, 6] = v; func[i, 6] = true;
        }
        m[Size - 8, 8] = 1; func[Size - 8, 8] = true;

        for (var i = 0; i < 9; i++)
        {
            if (i != 6) { func[8, i] = true; func[i, 8] = true; }
        }
        for (var i = 0; i < 8; i++) func[8, Size - 1 - i] = true;
        for (var i = 0; i < 7; i++) func[Size - 1 - i, 8] = true;

        var bitIndex = 0;
        var totalBits = codewords.Length * 8;
        var upward = true;
        for (var right = Size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var step = 0; step < Size; step++)
            {
                var y = upward ? Size - 1 - step : step;
                for (var dx = 0; dx < 2; dx++)
                {
                    var x = right - dx;
                    if (func[y, x]) continue;
                    var bit = bitIndex < totalBits
                        ? ((codewords[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1)
                        : 0;
                    bitIndex++;
                    if (IsMasked(mask, y, x)) bit ^= 1;
                    m[y, x] = (sbyte)bit;
                }
            }
            upward = !upward;
        }

        WriteFormatInfo(m, mask);
        return m;
    }

    private static void PlaceFinder(sbyte[,] m, bool[,] func, int ox, int oy)
    {
        for (var dy = -1; dy <= 7; dy++)
        {
            for (var dx = -1; dx <= 7; dx++)
            {
                int x = ox + dx, y = oy + dy;
                if (x < 0 || y < 0 || x >= Size || y >= Size) continue;
                var dark = dx >= 0 && dx <= 6 && dy >= 0 && dy <= 6 &&
                           (dx == 0 || dx == 6 || dy == 0 || dy == 6 || (dx >= 2 && dx <= 4 && dy >= 2 && dy <= 4));
                m[y, x] = (sbyte)(dark ? 1 : 0);
                func[y, x] = true;
            }
        }
    }

    private static void PlaceAlignment(sbyte[,] m, bool[,] func, int cx, int cy)
    {
        for (var dy = -2; dy <= 2; dy++)
        {
            for (var dx = -2; dx <= 2; dx++)
            {
                var dark = Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1;
                m[cy + dy, cx + dx] = (sbyte)(dark ? 1 : 0);
                func[cy + dy, cx + dx] = true;
            }
        }
    }

    private static bool IsMasked(int mask, int r, int c) => mask switch
    {
        0 => (r + c) % 2 == 0,
        1 => r % 2 == 0,
        2 => c % 3 == 0,
        3 => (r + c) % 3 == 0,
        4 => (r / 2 + c / 3) % 2 == 0,
        5 => ((r * c) % 2 + (r * c) % 3) == 0,
        6 => (((r * c) % 2 + (r * c) % 3) % 2) == 0,
        _ => (((r + c) % 2 + (r * c) % 3) % 2) == 0
    };

    private static void WriteFormatInfo(sbyte[,] m, int mask)
    {
        // ECC Level L (01) + mask -> 15-bit BCH format word
        int[] formatWords = { 0x77C4, 0x72F3, 0x7DAA, 0x789D, 0x662F, 0x6318, 0x6C41, 0x6976 };
        var word = formatWords[mask];
        for (var i = 0; i < 6; i++) m[8, i] = (sbyte)((word >> (14 - i)) & 1);
        m[8, 7] = (sbyte)((word >> 8) & 1);
        m[8, 8] = (sbyte)((word >> 7) & 1);
        m[7, 8] = (sbyte)((word >> 6) & 1);
        for (var i = 0; i < 6; i++) m[5 - i, 8] = (sbyte)((word >> (5 - i)) & 1);

        for (var i = 0; i < 8; i++) m[8, Size - 1 - i] = (sbyte)((word >> i) & 1);
        for (var i = 0; i < 7; i++) m[Size - 7 + i, 8] = (sbyte)((word >> (14 - i)) & 1);
    }

    private static int EvaluatePenalty(sbyte[,] m)
    {
        var score = 0;
        for (var y = 0; y < Size; y++)
        {
            var run = 1;
            for (var x = 1; x < Size; x++)
            {
                if (m[y, x] == m[y, x - 1]) { run++; if (run == 5) score += 3; else if (run > 5) score++; }
                else run = 1;
            }
        }
        for (var x = 0; x < Size; x++)
        {
            var run = 1;
            for (var y = 1; y < Size; y++)
            {
                if (m[y, x] == m[y - 1, x]) { run++; if (run == 5) score += 3; else if (run > 5) score++; }
                else run = 1;
            }
        }
        return score;
    }

    private static void AddBits(List<int> bits, int val, int count)
    {
        for (var i = count - 1; i >= 0; i--) bits.Add((val >> i) & 1);
    }

    private static byte[] ComputeReedSolomon(ReadOnlySpan<byte> data, int eccLen)
    {
        var gen = new byte[eccLen + 1];
        gen[0] = 1;
        byte root = 1;
        for (var i = 0; i < eccLen; i++)
        {
            for (var j = i + 1; j >= 1; j--)
                gen[j] = (byte)(gen[j] ^ GfMul(gen[j - 1], root));
            root = GfMul(root, 2);
        }

        var rem = new byte[eccLen];
        foreach (var b in data)
        {
            var factor = (byte)(b ^ rem[0]);
            Array.Copy(rem, 1, rem, 0, eccLen - 1);
            rem[eccLen - 1] = 0;
            for (var i = 0; i < eccLen; i++)
                rem[i] ^= GfMul(gen[i + 1], factor);
        }
        return rem;
    }

    private static byte GfMul(byte a, byte b)
    {
        byte res = 0;
        for (var i = 0; i < 8; i++)
        {
            if ((b & 1) != 0) res ^= a;
            var hi = (a & 0x80) != 0;
            a <<= 1;
            if (hi) a ^= 0x1D;
            b >>= 1;
        }
        return res;
    }
}
