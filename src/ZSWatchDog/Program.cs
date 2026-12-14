using ZSWatchDog.UI;

namespace ZSWatchDog;

internal static class Program
{
    private const string MutexName = @"Global\ZSWatchDog_SingleInstance_Mutex";

    [STAThread]
    private static void Main()
    {
        Mutex? mutex = null;
        bool createdNew;

        try
        {
            mutex = new Mutex(initiallyOwned: true, MutexName, out createdNew);
        }
        catch (UnauthorizedAccessException)
        {
            // The mutex exists but belongs to another user/session we cannot open -> an instance is running.
            createdNew = false;
        }

        if (!createdNew)
        {
            mutex?.Dispose();
            MessageBox.Show(
                "ZSWatchDog už beží. Nájdete ho ako ikonu v oblasti oznámení (System Tray).",
                "ZSWatchDog",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        try
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new TrayApplicationContext());
        }
        finally
        {
            mutex!.ReleaseMutex();
            mutex.Dispose();
        }
    }
}
