package app.alvis.home;

import android.app.*;
import android.content.Intent;
import android.content.pm.ServiceInfo;
import android.os.*;

/** Enquanto um envio anda ou o login está no navegador, o Android não pode suspender o app. A notificação mostra o andamento. */
public final class Moving extends Service {
    private static final int NOTE = 1;
    private final Handler clock = new Handler(Looper.getMainLooper());
    private final Runnable look = this::look;

    @Override public IBinder onBind(Intent intent) { return null; }

    @Override public int onStartCommand(Intent intent, int flags, int id) {
        getSystemService(NotificationManager.class).createNotificationChannel(new NotificationChannel("envios", "Envios", NotificationManager.IMPORTANCE_LOW));
        if (Build.VERSION.SDK_INT >= 29) startForeground(NOTE, note(), ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC); else startForeground(NOTE, note());
        clock.removeCallbacks(look); clock.post(look);
        return START_NOT_STICKY;
    }

    private Notification note() {
        int count = 0; long moved = 0, total = 0; String device = "";
        for (Transfer one : App.home.transfers()) if (one.active()) { count++; moved += one.moved; total += one.total; device = one.device.name; }
        if (count == 0 && App.entering()) return new Notification.Builder(this, "envios").setSmallIcon(getResources().getIdentifier("ic_user", "drawable", getPackageName()))
            .setContentTitle("Entrando na conta").setContentText("Depois de entrar, volte para o Alvis Home.").setOngoing(true).setOnlyAlertOnce(true)
            .setContentIntent(PendingIntent.getActivity(this, 0, new Intent(this, Main.class).setFlags(Intent.FLAG_ACTIVITY_NEW_TASK), PendingIntent.FLAG_IMMUTABLE)).build();
        return new Notification.Builder(this, "envios").setSmallIcon(getResources().getIdentifier("ic_transfer", "drawable", getPackageName()))
            .setContentTitle(count > 1 ? "Enviando para " + count + " destinos" : "Enviando para " + device).setContentText(Ui.size(moved) + " de " + Ui.size(total))
            .setProgress(1000, total == 0 ? 0 : (int) (moved * 1000 / total), total == 0).setOngoing(true).setOnlyAlertOnce(true)
            .setContentIntent(PendingIntent.getActivity(this, 0, new Intent(this, Main.class).setFlags(Intent.FLAG_ACTIVITY_NEW_TASK), PendingIntent.FLAG_IMMUTABLE)).build();
    }

    private void look() {
        if (!App.busy() && !App.entering()) { stopForeground(STOP_FOREGROUND_REMOVE); stopSelf(); return; }
        getSystemService(NotificationManager.class).notify(NOTE, note());
        clock.postDelayed(look, 700);
    }

    /** O Android limita quantas horas por dia um envio pode ficar em segundo plano. */
    @Override public void onTimeout(int id, int type) { stopSelf(); }
    @Override public void onDestroy() { clock.removeCallbacks(look); }
}
