using Oreo.Extensions;
using System.Collections;

namespace ProjectileDemo;

[OreoExtension(Id = "demo.projectile.behavior", Version = "1.0.0", Schema = 1)]
[OreoHookBinding(
    OreoAbi.HookFrameEnd,
    OreoAbi.HookScenarioStart,
    OreoAbi.HookScenarioEnd,
    OreoAbi.HookBulletUpdate,
    OreoAbi.HookBulletLateUpdate,
    OreoAbi.HookProjectileFrame,
    OreoAbi.HookLaunch)]
[OreoGlobal(OreoAbi.HookBulletUpdate, OreoAbi.HookBulletLateUpdate)]
public partial class ProjectileComponent : OreoExtensionBase
{
    private GameObject? _gameObject;
    private ExtensionContext? _context;

    [SaveField]
    public long Updates;

    [SaveField]
    public uint Marker = 7u;

    [SaveField]
    public long BulletUpdates;

    [SaveField]
    public long ProjectileDecisions;

    [SaveField]
    public long LaunchDecisions;

    [SaveField]
    public long FrameworkAwake;

    [SaveField]
    public long FrameworkStart;

    [SaveField]
    public long FrameworkUpdates;

    [SaveField]
    public long FrameworkLateUpdates;

    [SaveField]
    public long FrameworkCoroutineCompletions;

    private sealed class ProjectileBehaviour : OreoComponent
    {
        private readonly ProjectileComponent _owner;

        public ProjectileBehaviour(ProjectileComponent owner)
        {
            _owner = owner;
        }

        public override void Awake()
        {
            _owner.FrameworkAwake += 1;
            _owner.LogFramework("behaviour awake");
        }

        public override void Start()
        {
            _owner.FrameworkStart += 1;
            _owner.LogFramework("behaviour start");
        }

        public override void Update()
        {
            _owner.FrameworkUpdates += 1;
        }

        public override void LateUpdate()
        {
            _owner.FrameworkLateUpdates += 1;
        }

        public IEnumerator Countdown()
        {
            yield return new WaitFrames(0);
            _owner.FrameworkCoroutineCompletions += 1;
            _owner.LogFramework("coroutine complete");
        }
    }

    private void LogFramework(string message)
    {
        _context?.Log(message);
    }

    public override void OnRegister(ExtensionContext context)
    {
        _context = context;
        context.Log("ProjectileComponent registered");
        _gameObject = new GameObject("projectile-behaviour");
        var behaviour = _gameObject.AddComponent(new ProjectileBehaviour(this));
        _gameObject.StartCoroutine(behaviour.Countdown());
    }

    public override void OnFrame(long frame)
    {
        Updates += 2;
    }

    public override void OnTechnoUpdate(ref TechnoUpdateCall call)
    {
        _context?.Log("bound-filter-leak: TechnoUpdate");
    }

    public override void OnScenarioStart()
    {
        Marker = 9u;
    }

    public override void OnBulletUpdate(ref BulletUpdateCall call)
    {
        BulletUpdates += 1;
        _gameObject?.Update();
    }

    public override void OnBulletLateUpdate(ref BulletLateUpdateCall call)
    {
        BulletUpdates += 1;
        _gameObject?.LateUpdate();
    }

    public override void OnProjectileFrame(ref ProjectileFrameCall call)
    {
        ProjectileDecisions += 1;
        call.Flags = 2; // SET_VELOCITY
        call.VelocityX = 3 << 16;
        call.VelocityY = 4 << 16;
        call.VelocityZ = 5 << 16;
        call.Data0 = 0x1234UL;
        call.Handled = true;
    }

    public override void OnLaunch(ref LaunchCall call)
    {
        LaunchDecisions += 1;
        call.Kind = 3; // waypoints
        call.PointCount = 1;
        call.Speed = 0;
        call.Points = new long[48];
        call.Points[0] = 100;
        call.Points[1] = 200;
        call.Points[2] = 300;
        call.Handled = true;
    }
}
