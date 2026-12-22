package app.alvis.home;

import android.media.*;

/** Toca o som do PC. O que não couber na espera é jogado fora, para o som não ficar atrás da imagem. */
final class Speaker {
    private AudioTrack track;

    Speaker(boolean direct) {
        AudioFormat format = new AudioFormat.Builder().setSampleRate(Sound.RATE).setChannelMask(AudioFormat.CHANNEL_OUT_STEREO).setEncoding(AudioFormat.ENCODING_PCM_16BIT).build();
        int least = AudioTrack.getMinBufferSize(Sound.RATE, AudioFormat.CHANNEL_OUT_STEREO, AudioFormat.ENCODING_PCM_16BIT), wait = Sound.RATE * 4 * (direct ? 120 : 900) / 1000;
        try {
            track = new AudioTrack.Builder().setAudioAttributes(new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MOVIE).build())
                .setAudioFormat(format).setBufferSizeInBytes(Math.max(least, wait)).setTransferMode(AudioTrack.MODE_STREAM).build();
            track.play();
        } catch (IllegalArgumentException | UnsupportedOperationException | IllegalStateException e) { track = null; }
    }

    synchronized void play(short[] piece) { if (track != null) track.write(piece, 0, piece.length, AudioTrack.WRITE_NON_BLOCKING); }
    synchronized void close() { if (track == null) return; try { track.pause(); track.flush(); } catch (IllegalStateException ignored) { } track.release(); track = null; }
}
