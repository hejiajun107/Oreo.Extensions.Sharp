namespace Vera20k;

public static class Techno
{
    /// <summary>Alive and not in limbo. Death animations can still be on the map;
    /// also check HealthPercent when looking for living combatants.</summary>
    public static bool OnMap(long techno) => Sim.Get(techno, Prop.OnMap) != 0;

    /// <summary>Whether the object stands on a high bridge deck. Low bridges return false.</summary>
    public static bool OnBridge(long techno) => Sim.Get(techno, Prop.OnBridge) != 0;

    public static long Health(long t)
    {
    return Sim.Get(t, Prop.Health);
  }
    public static Status SetHealth(long t, long health)
    {
    return Sim.Set(t, Prop.Health, health);
  }
    public static long Owner(long t)
    {
    return Sim.Get(t, Prop.Owner);
  }
    public static Status SetOwner(long t, long house)
    {
    return Sim.Set(t, Prop.Owner, house);
  }
    public static long TypeRef(long t)
    {
    return Sim.Get(t, Prop.Type);
  }
    public static Mission Mission(long t)
    {
    return (Mission)((int)Sim.Get(t, Prop.Mission));
  }
    public static Status SetMission(long t, Mission mission)
    {
    return Sim.Set(t, Prop.Mission, (long)mission);
  }
    public static long Ammo(long t)
    {
    return Sim.Get(t, Prop.Ammo);
  }
    public static Status SetAmmo(long t, long ammo)
    {
    return Sim.Set(t, Prop.Ammo, ammo);
  }
    public static Status SetOnline(long t, bool online)
    {
    return Sim.Set(t, Prop.Online, online ? 1 : 0);
  }
    public static Layer Layer(long t)
    {
    return (Layer)((int)Sim.Get(t, Prop.Layer));
  }
    public static long Target(long t)
    {
    return Sim.Get(t, Prop.Target);
  }
    public static long Experience(long t)
    {
    return Sim.Get(t, Prop.Experience);
  }
    public static long Storage(long t)
    {
    return Sim.Get(t, Prop.Storage);
  }
    public static long Transport(long t)
    {
    return Sim.Get(t, Prop.Transport);
  }
    public static long PassengerCount(long t)
    {
    return Sim.Get(t, Prop.PassengerCount);
  }
    public static long TransportSpaceLeft(long t)
    {
    return Sim.Get(t, Prop.TransportSpaceLeft);
  }
    public static long DisguiseType(long t)
    {
    return Sim.Get(t, Prop.DisguiseType);
  }
    public static long DisguiseOwner(long t)
    {
    return Sim.Get(t, Prop.DisguiseOwner);
  }
    public static bool Moving(long t)
    {
    return Sim.Get(t, Prop.Moving) != 0;
  }
    public static long Facing(long t)
    {
    return Sim.Get(t, Prop.Facing);
  }
    public static long TurretFacing(long t)
    {
    return Sim.Get(t, Prop.TurretFacing);
  }
    public static long Armor(long t)
    {
    return Sim.Get(t, Prop.Armor);
  }
    public static long Cell(long t)
    {
    return Sim.Get(t, Prop.Cell);
  }
}

public static class House
{
    public static long Money(long h)
    {
    return Sim.Get(h, Prop.Money);
  }
    public static string Name(long h)
    {
    return Sim.GetText(h, Prop.Name);
  }
    public static bool IsHuman(long h)
    {
    return Sim.Get(h, Prop.IsHuman) != 0;
  }
    public static bool IsDefeated(long h)
    {
    return Sim.Get(h, Prop.IsDefeated) != 0;
  }
    public static Status Order(long h, Order order)
    {
    return Sim.Order(h, order);
  }
    public static long FromIndex(int index) => Refs.House(index);
}

public static class Globals
{
    /// <summary>The house assigned to this bot instance, or zero in a mod/map rules module.</summary>
    public static long SeatHouse() => Sim.Get(Refs.Global, Prop.SeatHouse);

    public static long Frame()
    {
    return Sim.Get(Refs.Global, Prop.Frame);
  }
    public static long Difficulty()
    {
    return Sim.Get(Refs.Global, Prop.Difficulty);
  }
    public static long MissionTimer()
    {
    return Sim.Get(Refs.Global, Prop.MissionTimer);
  }
    public static bool MissionTimerRunning()
    {
    return Sim.Get(Refs.Global, Prop.MissionTimerRunning) != 0;
  }
    public static long AmbientLight()
    {
    return Sim.Get(Refs.Global, Prop.AmbientLight);
  }
    public static bool IonStormActive()
    {
    return Sim.Get(Refs.Global, Prop.IonStormActive) != 0;
  }
}
