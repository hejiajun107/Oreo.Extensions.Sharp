using Vera20k;

public sealed class Mod : RulesModule
{
    private static readonly long House = Refs.House(0);
    private readonly Variable localFlag = Variable.Local(5);

    public override void OnScenarioStart() => Sim.Log("minimal-rules: started");

    public override void OnFrame()
    {
        int frame = Sim.Frame();
        if (frame % 15 == 0 && Sim.AddMoney(House, 100) == Status.Ok)
            Sim.Log("minimal-rules: paid 100");
        if (frame == 30)
            localFlag.Set(1);
    }
}
