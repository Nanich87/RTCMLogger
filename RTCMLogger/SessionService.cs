namespace RTCMLogger
{
    using System;
    using Android.App;
    using Android.Content;
    using Android.Content.PM;
    using Android.OS;

    /// <summary>
    /// Keeps the process, the GNSS receiver and the CPU running while another app is on the screen.
    /// The session itself lives in MainActivity; this service only holds it alive.
    /// </summary>
    [Service(Exported = false, ForegroundServiceType = ForegroundService.TypeLocation)]
    public sealed class SessionService : Service
    {
        const string ChannelId = "session";
        const int NotificationId = 1;

        PowerManager.WakeLock _wake;

        public static void Start(Context context)
        {
            var intent = new Intent(context, typeof(SessionService));
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                context.StartForegroundService(intent);
            }
            else
            {
                context.StartService(intent);
            }
        }

        public static void Stop(Context context)
        {
            context.StopService(new Intent(context, typeof(SessionService)));
        }

        public override IBinder OnBind(Intent intent)
        {
            return null;
        }

        public override StartCommandResult OnStartCommand(Intent intent, StartCommandFlags flags, int startId)
        {
            Notification notification = BuildNotification();
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                StartForeground(NotificationId, notification, ForegroundService.TypeLocation);
            }
            else
            {
                StartForeground(NotificationId, notification);
            }

            if (_wake == null)
            {
                var power = (PowerManager)GetSystemService(PowerService);
                _wake = power.NewWakeLock(WakeLockFlags.Partial, "RTCMLogger:session");
                _wake.SetReferenceCounted(false);
                _wake.Acquire();
            }

            // a restarted process has no session to keep alive
            return StartCommandResult.NotSticky;
        }

        public override void OnDestroy()
        {
            if (_wake != null)
            {
                _wake.Release();
                _wake = null;
            }

            base.OnDestroy();
        }

        Notification BuildNotification()
        {
            var open = new Intent(this, typeof(MainActivity));
            open.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
            PendingIntent tap = PendingIntent.GetActivity(this, 0, open, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

            Notification.Builder builder;
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                var manager = (NotificationManager)GetSystemService(NotificationService);
                manager.CreateNotificationChannel(new NotificationChannel(ChannelId, "Recording", NotificationImportance.Low));
                builder = new Notification.Builder(this, ChannelId);
            }
            else
            {
                builder = new Notification.Builder(this);
            }

            return builder
                .SetContentTitle("RTCMLogger is running")
                .SetContentText("Recording GNSS measurements")
                .SetSmallIcon(Resource.Drawable.appicon_monochrome)
                .SetContentIntent(tap)
                .SetOngoing(true)
                .Build();
        }
    }
}
