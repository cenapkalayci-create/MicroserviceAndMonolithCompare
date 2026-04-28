namespace MikroTez.Contracts.Dtos;

public record SayfaliSonucDto<T>(
    IReadOnlyList<T> Veriler,
    int Sayfa,
    int Boyut,
    long ToplamKayit);
