namespace BoxProxyPC.Services;

public static class AppServices
{
    public static SettingsService Settings { get; private set; }
    public static MihomoApi Api { get; private set; }
    public static KernelManager Kernel { get; private set; }
    public static SystemProxyManager SysProxy { get; private set; }
    public static BackupService Backup { get; private set; }
    public static TrayManager Tray { get; private set; }
    public static UpdateService Updates { get; private set; }
    public static SubscriptionService Subs { get; private set; }
    public static ProfileService Profiles { get; private set; }

    public static void Initialize()
    {
        Settings = new SettingsService();
        Settings.Load();
        Api = new MihomoApi();
        Kernel = new KernelManager(Api);
        SysProxy = new SystemProxyManager(Settings);
        Backup = new BackupService(Settings, Kernel, Api);
        Tray = new TrayManager();
        Updates = new UpdateService(Settings, Kernel, Api);
        Subs = new SubscriptionService(Settings, Kernel, Api);
        Profiles = new ProfileService(Backup);
    }
}
