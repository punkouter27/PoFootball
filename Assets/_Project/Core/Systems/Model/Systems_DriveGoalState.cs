namespace PoFootball.Models
{
    /// <summary>
    /// High-level strategic drive goal selected by the 6-node HTN Lite planner (#12).
    /// </summary>
    public enum Systems_DriveGoalState
    {
        EstablishRun = 0,
        PlayActionShot = 1,
        BalancedDrive = 2,
        RedZonePunch = 3,
        TwoMinuteDrill = 4,
        ClockDrain = 5
    }
}
