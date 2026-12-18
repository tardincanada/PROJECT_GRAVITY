namespace Gravity
{
    /// <summary>
    /// Unidades da simulação: comprimento em milhares de anos-luz (kly), tempo em milhões de anos (Myr),
    /// massa em 10^10 massas solares. Nessas unidades G vale ~1,561 e 1 kly/Myr = 299,8 km/s (0,1% da luz).
    /// </summary>
    public static class Units
    {
        /// <summary>Constante gravitacional em kly³ / (10^10 Msol · Myr²).</summary>
        public const float G = 1.5612f;

        /// <summary>1 kly/Myr em km/s.</summary>
        public const float KmPerSecond = 299.79f;
    }
}
