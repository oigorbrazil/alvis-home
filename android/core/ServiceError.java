package app.alvis.home;

import java.io.IOException;

/** O serviço de contas não fez o que foi pedido. A mensagem já está em palavras para a pessoa. */
final class ServiceError extends IOException {
    final String code;
    /** O serviço entendeu e disse não. Fora isso, vale tentar de novo. */
    final boolean refused;
    ServiceError(String message) { this(message, "", false); }
    ServiceError(String message, String code, boolean refused) { super(message); this.code = code; this.refused = refused; }
}
