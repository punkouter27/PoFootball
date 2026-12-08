namespace PoFootball.Models
{
    /// <summary>
    /// Visual and acoustic archetype of the procedurally generated stadium bowl.
    /// Presentation-only: never alters simulation dynamics or ML-Agents contracts.
    /// </summary>
    public enum Systems_StadiumArchetype
    {
        OpenAir = 0,
        Dome = 1,
        ColdWeather = 2,
        Coastal = 3,
        PrimeTimeBowl = 4
    }
}
