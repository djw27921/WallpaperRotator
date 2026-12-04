using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("图片壁纸轮播")]
[assembly: AssemblyDescription("静默启动图片壁纸轮播脚本")]
[assembly: AssemblyProduct("图片壁纸轮播")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace WallpaperRotatorLauncher
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            try
            {
                string appRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app");
                string scriptPath = Path.Combine(appRoot, "WallpaperRotator.ps1");
                if (!File.Exists(scriptPath))
                {
                    MessageBox.Show(
                        "找不到 app\\WallpaperRotator.ps1。请完整解压发布包后再启动。",
                        "图片壁纸轮播",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    return;
                }

                string powerShellPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.System),
                    @"WindowsPowerShell\v1.0\powershell.exe");
                if (!File.Exists(powerShellPath))
                {
                    MessageBox.Show(
                        "找不到 Windows PowerShell，无法启动壁纸轮播。",
                        "图片壁纸轮播",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    return;
                }

                ProcessStartInfo startInfo = new ProcessStartInfo();
                startInfo.FileName = powerShellPath;
                startInfo.Arguments = "-NoProfile -STA -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + scriptPath + "\"";
                if (Array.Exists(args, argument =>
                    string.Equals(argument, "--preview", StringComparison.OrdinalIgnoreCase)))
                    startInfo.Arguments += " -Preview";
                startInfo.WorkingDirectory = appRoot;
                startInfo.UseShellExecute = false;
                startInfo.CreateNoWindow = true;
                startInfo.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(startInfo);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "无法启动壁纸轮播：\r\n" + ex.Message,
                    "图片壁纸轮播",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }
    }
}
