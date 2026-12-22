package app.alvis.home;

import java.io.IOException;

/** O som que vem do PC: 48 mil amostras por segundo, em dois canais. O formato está explicado em core/Sound.cs. */
final class Sound {
    static final int RATE = 48000;
    private static final int[] MOVE = {-1, -1, -1, -1, 2, 4, 6, 8};
    private static final int[] STEPS = {
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658,
        724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767};
    private int before;

    short[] open(byte[] body) throws IOException {
        if (body.length >= 2 && body[0] == 1 && body[1] == 0 && (body.length - 2) % 4 == 0) {
            short[] made = new short[(body.length - 2) / 2];
            for (int i = 0; i < made.length; i++) made[i] = (short) (body[2 + i * 2] & 255 | body[3 + i * 2] << 8);
            return made;
        }
        if (body.length < 5 || body[0] != 1 || body[1] != 1 || body[4] < 0 || body[4] >= STEPS.length) throw new IOException("A conexão foi alterada no caminho.");
        int last = (short) (body[2] & 255 | body[3] << 8), index = body[4]; short[] made = new short[(body.length - 5) * 8];
        for (int i = 0; i < made.length / 4; i++) {
            int code = body[5 + i / 2] >> (i % 2 * 4) & 15, step = STEPS[index], change = step >> 3;
            if ((code & 1) != 0) change += step >> 2; if ((code & 2) != 0) change += step >> 1; if ((code & 4) != 0) change += step;
            last = Math.max(Short.MIN_VALUE, Math.min(Short.MAX_VALUE, last + ((code & 8) != 0 ? -change : change)));
            index = Math.max(0, Math.min(STEPS.length - 1, index + MOVE[code & 7]));
            made[i * 4] = made[i * 4 + 1] = (short) ((before + last) / 2); made[i * 4 + 2] = made[i * 4 + 3] = (short) last; before = last;
        }
        return made;
    }
}
