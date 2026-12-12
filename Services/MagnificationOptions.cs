namespace Dock.Services;

/// <summary>
/// Parâmetros do efeito de magnificação do dock. Ficam centralizados aqui e
/// são persistidos em config.json, facilitando o ajuste sem recompilar.
/// </summary>
public sealed class MagnificationOptions
{
    /// <summary>Ampliação máxima do ícone sob o cursor (1.65 = 65% maior).</summary>
    public double MaxScale { get; set; } = 1.65;

    /// <summary>Raio horizontal de influência, em DIPs (independente do DPI).</summary>
    public double InfluenceRadius { get; set; } = 140;

    /// <summary>Rigidez da mola que anima a escala.</summary>
    public double SpringStiffness { get; set; } = 420;

    /// <summary>Amortecimento da mola; mais alto = retorno mais contido.</summary>
    public double SpringDamping { get; set; } = 34;

    /// <summary>Espaço mínimo entre as bordas de dois ícones ampliados.</summary>
    public double Gap { get; set; } = 2;

    /// <summary>Suavização do ponteiro; valores maiores seguem o mouse mais de perto.</summary>
    public double PointerSmoothing { get; set; } = 26;

    public void Normalize()
    {
        MaxScale = Math.Clamp(MaxScale, 1.0, 2.2);
        InfluenceRadius = Math.Clamp(InfluenceRadius, 40, 400);
        SpringStiffness = Math.Clamp(SpringStiffness, 80, 1200);
        SpringDamping = Math.Clamp(SpringDamping, 6, 120);
        Gap = Math.Clamp(Gap, 0, 40);
        PointerSmoothing = Math.Clamp(PointerSmoothing, 4, 80);
    }
}
