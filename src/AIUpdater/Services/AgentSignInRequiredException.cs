namespace AIUpdater.Services;

internal sealed class AgentSignInRequiredException() : InvalidOperationException(
    "Для перевода запустите agy в терминале, войдите в аккаунт Antigravity и повторите обработку. Сохранённый перевод останется на месте.");
