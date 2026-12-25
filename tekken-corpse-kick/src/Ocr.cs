using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace TekkenCorpseKick
{
    /// <summary>
    /// 画面キャプチャと OCR。OCR は Windows 標準の Windows.Media.Ocr を
    /// 標準搭載の PowerShell 5.1 経由で呼び出す（追加インストール不要）。
    /// </summary>
    public static class OcrReader
    {
        const string Script = @"param([string]$Path)
$ErrorActionPreference = 'Stop'
try {
  [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
  Add-Type -AssemblyName System.Runtime.WindowsRuntime
  $null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
  $null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
  $null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics, ContentType = WindowsRuntime]
  $asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
      $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
  function Await($op, $type) {
    $task = $asTask.MakeGenericMethod($type).Invoke($null, @($op))
    $null = $task.Wait(-1)
    $task.Result
  }
  $file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($Path)) ([Windows.Storage.StorageFile])
  $stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
  $decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
  $bmp = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
  $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
  if ($engine -eq $null) { throw 'Windows の OCR 用の言語データがありません（設定 > 時刻と言語 > 言語 で言語機能を追加してください）' }
  $result = Await ($engine.RecognizeAsync($bmp)) ([Windows.Media.Ocr.OcrResult])
  foreach ($line in $result.Lines) { $line.Text }
} catch {
  [Console]::Error.WriteLine($_.Exception.Message)
  exit 1
}
";

        static string ScriptPath()
        {
            string p = Path.Combine(AppSettings.DataDir, "ocr.ps1");
            // PowerShell 5.1 が日本語を正しく読めるよう BOM 付き UTF-8 で保存
            File.WriteAllText(p, Script, new UTF8Encoding(true));
            return p;
        }

        /// <summary>設定の範囲（% 指定）を、プライマリ画面上のピクセル範囲に直す。</summary>
        public static Rectangle RegionPixels(AppSettings s)
        {
            Rectangle scr = Screen.PrimaryScreen.Bounds;
            int x = scr.X + (int)Math.Round(scr.Width * s.RegionX / 100.0);
            int y = scr.Y + (int)Math.Round(scr.Height * s.RegionY / 100.0);
            int w = (int)Math.Round(scr.Width * s.RegionW / 100.0);
            int h = (int)Math.Round(scr.Height * s.RegionH / 100.0);
            if (w < 4) w = 4;
            if (h < 4) h = 4;
            if (x < scr.Left) x = scr.Left;
            if (y < scr.Top) y = scr.Top;
            if (x + w > scr.Right) w = scr.Right - x;
            if (y + h > scr.Bottom) h = scr.Bottom - y;
            if (w < 4) w = 4;
            if (h < 4) h = 4;
            return new Rectangle(x, y, w, h);
        }

        /// <summary>範囲を撮影し、OCR しやすいよう拡大した画像を返す。</summary>
        public static Bitmap Capture(AppSettings s)
        {
            Rectangle r = RegionPixels(s);
            using (Bitmap raw = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(raw))
                {
                    g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                }
                int scale = 1;
                if (r.Height < 120) scale = 3;
                else if (r.Height < 240) scale = 2;
                if (scale == 1) return new Bitmap(raw);
                Bitmap big = new Bitmap(r.Width * scale, r.Height * scale, PixelFormat.Format24bppRgb);
                using (Graphics g2 = Graphics.FromImage(big))
                {
                    g2.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g2.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g2.DrawImage(raw, new Rectangle(0, 0, big.Width, big.Height));
                }
                return big;
            }
        }

        /// <summary>画像を OCR して文字列（複数行）を返す。失敗時は null と error。</summary>
        public static string Recognize(Bitmap bmp, out string error)
        {
            error = null;
            string png = Path.Combine(Path.GetTempPath(), "tck_ocr_" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                bmp.Save(png, ImageFormat.Png);
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + ScriptPath() + "\" \"" + png + "\"";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                using (Process p = Process.Start(psi))
                {
                    // 標準エラーは別スレッドで読む（詰まり防止）
                    StringBuilder errSb = new StringBuilder();
                    p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data != null) errSb.AppendLine(e.Data);
                    };
                    p.BeginErrorReadLine();
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(30000))
                    {
                        try { p.Kill(); } catch (Exception) { }
                        error = "OCR がタイムアウトしました";
                        return null;
                    }
                    p.WaitForExit();
                    if (p.ExitCode != 0)
                    {
                        string m = errSb.ToString().Trim();
                        error = m.Length > 0 ? m : "OCR に失敗しました";
                        return null;
                    }
                    return output.Replace("﻿", "");
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
            finally
            {
                try { if (File.Exists(png)) File.Delete(png); } catch (Exception) { }
            }
        }

        /// <summary>OCR の結果から ID を取り出す（いちばん長い行から空白を除いたもの）。</summary>
        public static string ExtractId(string text)
        {
            if (text == null) return "";
            string best = "";
            foreach (string line in text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = Norm.Id(line);
                if (t.Length > best.Length) best = t;
            }
            return best;
        }
    }
}
