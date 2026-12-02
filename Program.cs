// Entry point and file details for CursorBorder.exe.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;

[assembly: AssemblyTitle("Cursor Border")]
[assembly: AssemblyProduct("Cursor Border")]
[assembly: AssemblyDescription("Shows which monitor your mouse cursor is on")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")] // needed for per-monitor scaling

static class Program {
    [STAThread]
    static void Main() {
        try {
            Assembly me = Assembly.GetExecutingAssembly();
            string xaml;
            using (StreamReader r = new StreamReader(me.GetManifestResourceStream("Panel.xaml"))) xaml = r.ReadToEnd();
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cursor Border");
            App.Run(xaml, me.Location, "", Path.Combine(data, "settings.txt"));
        } catch (Exception ex) {
            App.Log(ex);
            System.Windows.Forms.MessageBox.Show("Cursor Border had a problem and needs to close:\n\n" + ex, "Cursor Border");
        }
    }
}
