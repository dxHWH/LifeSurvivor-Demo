using System;
using System.Collections.Generic;
using System.Linq;
using GamePlayArchitecture;

// 直接编译正式 ActorComponentScope；替身只记录回调，不替代协调器，不模拟 Unity 原生生命周期。
internal static class ActorComponentChecks
{
    private sealed class Context : ActorComponentContext
    {
    }

    private sealed class Component : IActorComponentLifecycle
    {
        internal string Name;
        internal List<string> Calls;
        internal bool Enabled = true;
        internal int Order;
        internal int Initialized;
        internal int Started;
        internal int Stopped;
        internal int Acquired;
        internal int Released;
        internal int Destroyed;
        internal Action Init;
        internal Action Begin;
        internal Action End;
        internal Action Acquire;
        internal Action Release;
        internal Action DestroyAction;

        public int InitializationOrder => Order;

        public bool CanStart => Enabled;

        public void Initialize()
        {
            ++Initialized;
            Calls.Add(Name + ".init");
            Init?.Invoke();
        }

        public void Start(ActorComponentContext context)
        {
            ++Started;
            Calls.Add(Name + ".start");
            Begin?.Invoke();
        }

        public void Stop(ActorComponentStopReason reason)
        {
            ++Stopped;
            Calls.Add(Name + ".stop");
            End?.Invoke();
        }

        public void PoolAcquire()
        {
            ++Acquired;
            Calls.Add(Name + ".acquire");
            Acquire?.Invoke();
        }

        public void PoolRelease()
        {
            ++Released;
            Calls.Add(Name + ".release");
            Release?.Invoke();
        }

        public void Destroy()
        {
            ++Destroyed;
            Calls.Add(Name + ".destroy");
            DestroyAction?.Invoke();
        }
    }

    private sealed class Set : IDisposable
    {
        internal readonly List<string> Calls = new List<string>();
        internal readonly List<Exception> Errors = new List<Exception>();
        internal readonly Component Contact;
        internal readonly Component Dash;
        internal readonly Component Slam;
        internal readonly ActorComponentScope Scope;

        internal Set()
        {
            Contact = new Component
            {
                Name = "contact",
                Order = 0,
                Calls = Calls
            };
            Dash = new Component
            {
                Name = "dash",
                Order = 10,
                Calls = Calls
            };
            Slam = new Component
            {
                Name = "slam",
                Order = 20,
                Calls = Calls
            };
            // 故意打乱传入顺序，覆盖实际 Prefab 的序列化顺序与依赖顺序不一致的情况。
            Scope = new ActorComponentScope(new[]
            {
                Slam,
                Contact,
                Dash
            }, Errors.Add);
        }

        public void Dispose() => Scope.Dispose();
    }

    private static int _passed;

    private static void Need(bool value, string message)
    {
        if (!value)
        {
            throw new Exception(message);
        }
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private static void Check(string name, Action check)
    {
        check();
        ++_passed;
        Console.WriteLine("PASS " + name);
    }

    private static void Sequence(Set set, string expected) => Need(string.Join(",", set.Calls) == expected, string.Join(",", set.Calls));

    private static void Stopped(Set set) => Need(!set.Scope.IsRunning(set.Contact) && !set.Scope.IsRunning(set.Dash) &&
        !set.Scope.IsRunning(set.Slam), "仍有组件处于运行状态");

    public static int Main()
    {
        try
        {
            Check("依赖正序初始化启动，逆序停止", () =>
{
    using var set = new Set();
    Need(set.Scope.Start(new Context()), "启动失败");
    set.Scope.Stop(ActorComponentStopReason.Retired);
    Sequence(set, "contact.init,dash.init,slam.init,contact.start,dash.start,slam.start,slam.stop,dash.stop,contact.stop");
    Stopped(set);
});
            Check("同一上下文重复开始不重复授予", () =>
{
    using var set = new Set();
    var context = new Context();
    set.Scope.Start(context);
    set.Scope.Start(context);
    set.Scope.Initialize();
    Need(set.Contact.Initialized == 1 && set.Contact.Started == 1 && set.Contact.Stopped == 0, "重复初始化");
});
            Check("新上下文先清旧局再启动且只初始化一次", () =>
{
    using var set = new Set();
    set.Scope.Start(new Context());
    set.Calls.Clear();
    set.Scope.Start(new Context());
    Sequence(set, "slam.stop,dash.stop,contact.stop,contact.start,dash.start,slam.start");
    Need(set.Slam.Initialized == 1, "一次性初始化被重做");
});
            Check("退休停用归还销毁重复到达只停止一次", () =>
{
    using var set = new Set();
    set.Scope.PoolAcquire();
    set.Scope.Start(new Context());
    set.Scope.Stop(ActorComponentStopReason.Retired);
    set.Scope.Stop(ActorComponentStopReason.Disabled);
    set.Scope.PoolRelease();
    set.Scope.PoolRelease();
    set.Scope.Dispose();
    set.Scope.Dispose();
    Need(set.Contact.Stopped == 1 && set.Contact.Released == 1 && set.Contact.Destroyed == 1, "重复释放");
});
            Check("多次池复用保留实例初始化，重新配对借出归还", () =>
{
    using var set = new Set();
    for (int i = 0; i < 3; ++i)
    {
        set.Scope.PoolAcquire();
        set.Scope.Start(new Context());
        set.Scope.Stop(ActorComponentStopReason.Retired);
        Need(set.Contact.Released == i, "提前跳过安全归还边界");
        set.Scope.PoolRelease();
    }
    Need(set.Contact.Initialized == 1 && set.Contact.Started == 3 && set.Contact.Acquired == 3 && set.Contact.Released == 3, "租用配对错误");
});
            Check("启动抛错也回滚半初始化组件并可开始新上下文", () =>
{
    using var set = new Set();
    set.Dash.Begin = () => throw new InvalidOperationException("start failed");
    Throws<InvalidOperationException>(() => set.Scope.Start(new Context()));
    Stopped(set);
    Need(set.Dash.Stopped == 1 && set.Contact.Stopped == 1 && set.Slam.Started == 0 && set.Slam.Stopped == 0, "回滚范围错误");
    set.Dash.Begin = null;
    Need(set.Scope.Start(new Context()), "下一局不能启动");
});
            Check("清理异常记录后继续撤销其他组件", () =>
{
    using var set = new Set();
    set.Scope.Start(new Context());
    set.Slam.End = () => throw new InvalidOperationException("stop failed");
    set.Scope.Stop(ActorComponentStopReason.Retired);
    Need(set.Errors.Count == 1 && set.Contact.Stopped == 1 && set.Dash.Stopped == 1, "清理链被异常中断");
    Stopped(set);
});
            Check("启动中同步结束不再启动后续技能", () =>
{
    using var set = new Set();
    set.Dash.Begin = () => set.Scope.Stop(ActorComponentStopReason.Retired);
    Need(!set.Scope.Start(new Context()), "已退休仍报告开始成功");
    Stopped(set);
    Need(set.Slam.Started == 0 && set.Dash.Stopped == 1 && set.Contact.Stopped == 1, "同步退出未中止");
});
            Check("停止回调可重复停止但不能重新开局", () =>
{
    using var set = new Set();
    set.Scope.Start(new Context());
    set.Slam.End = () =>
{
    set.Scope.Stop(ActorComponentStopReason.Retired);
    Throws<InvalidOperationException>(() => set.Scope.Start(new Context()));
};
    set.Scope.Stop(ActorComponentStopReason.ContextEnded);
    Stopped(set);
    Need(set.Contact.Stopped == 1 && set.Slam.Stopped == 1 && set.Errors.Count == 0, "停止重入错误");
});
            Check("单独停用只停止该组件且阻止清理中重启", () =>
{
    using var set = new Set();
    set.Scope.Start(new Context());
    set.Dash.End = () => Throws<InvalidOperationException>(() => set.Scope.Start(new Context()));
    set.Scope.StopComponent(set.Dash, ActorComponentStopReason.Disabled);
    set.Scope.StopComponent(set.Dash, ActorComponentStopReason.Disabled);
    Need(set.Dash.Stopped == 1 && set.Scope.IsRunning(set.Contact) && set.Errors.Count == 0, "单组件清理错误");
});
            Check("未启用组件不授予技能也不虚假停止", () =>
{
    using var set = new Set();
    set.Slam.Enabled = false;
    set.Scope.Start(new Context());
    set.Scope.Stop(ActorComponentStopReason.ContextEnded);
    Need(set.Slam.Initialized == 1 && set.Slam.Started == 0 && set.Slam.Stopped == 0, "禁用组件被启动");
});
            Check("单组件停止中触发全体退休不能遗漏其他技能", () =>
{
    using var set = new Set();
    set.Scope.Start(new Context());
    set.Dash.End = () => set.Scope.Stop(ActorComponentStopReason.Retired);
    set.Scope.StopComponent(set.Dash, ActorComponentStopReason.Disabled);
    Stopped(set);
    Need(set.Contact.Stopped == 1 && set.Dash.Stopped == 1 && set.Slam.Stopped == 1, "单组件重入吞掉全体清理");
});
            Check("销毁单个组件后不被后续上下文复活", () =>
{
    using var set = new Set();
    set.Scope.PoolAcquire();
    set.Scope.Start(new Context());
    set.Scope.DestroyComponent(set.Dash);
    set.Scope.Start(new Context());
    Need(set.Dash.Started == 1 && set.Dash.Stopped == 1 && set.Dash.Released == 1 && set.Dash.Destroyed == 1, "已销毁组件复活");
});
            Check("启动中销毁统一释放已创建资源", () =>
{
    using var set = new Set();
    set.Scope.PoolAcquire();
    set.Dash.Begin = set.Scope.Dispose;
    Need(!set.Scope.Start(new Context()), "销毁后仍报告开始成功");
    Need(set.Contact.Stopped == 1 && set.Slam.Started == 0 && set.Slam.Released == 1 && set.Dash.Destroyed == 1, "销毁遗漏资源");
    Throws<ObjectDisposedException>(() => set.Scope.Start(new Context()));
});
            Check("一次性初始化失败拒绝重用并销毁部分资源", () =>
{
    using var set = new Set();
    set.Dash.Init = () => throw new InvalidOperationException("init failed");
    Throws<InvalidOperationException>(set.Scope.Initialize);
    Throws<InvalidOperationException>(set.Scope.Initialize);
    set.Scope.Dispose();
    Need(set.Dash.Initialized == 1 && set.Dash.Destroyed == 1 && set.Contact.Destroyed == 1 && set.Slam.Initialized == 0, "一次性失败错误重试或遗漏清理");
});
            Check("借出中失败仍配对归还，归还回调不能开始技能", () =>
{
    using var set = new Set();
    set.Dash.Acquire = () => throw new InvalidOperationException("acquire failed");
    Throws<InvalidOperationException>(set.Scope.PoolAcquire);
    set.Dash.Release = () => Throws<InvalidOperationException>(() => set.Scope.Start(new Context()));
    set.Scope.PoolRelease();
    Need(set.Contact.Released == 1 && set.Dash.Released == 1 && set.Slam.Released == 0 && set.Errors.Count == 0, "部分借出未配对");
});
            Check("借出中退休中止后续组件借出", () =>
{
    using var set = new Set();
    set.Dash.Acquire = () => set.Scope.Stop(ActorComponentStopReason.Retired);
    set.Scope.PoolAcquire();
    set.Scope.PoolRelease();
    Need(set.Dash.Acquired == 1 && set.Slam.Acquired == 0 && set.Dash.Released == 1, "退休后继续借出");
});
            Check("重复登记和空上下文被拒绝", () =>
{
    using var set = new Set();
    Throws<ArgumentException>(() => new ActorComponentScope(new[]
    {
        set.Contact,
        set.Contact
    }, set.Errors.Add));
    Throws<ArgumentNullException>(() => set.Scope.Start(null));
    Need(set.Contact.Started == 0, "非法上下文已启动");
});
            Check("销毁回调禁止重启，异常不阻断其余实例资源释放", () =>
{
    using var set = new Set();
    set.Scope.PoolAcquire();
    set.Scope.Start(new Context());
    set.Dash.DestroyAction = () => Throws<InvalidOperationException>(() => set.Scope.Start(new Context()));
    set.Scope.DestroyComponent(set.Dash);
    set.Slam.DestroyAction = () => throw new InvalidOperationException("destroy failed");
    set.Scope.Dispose();
    Need(set.Contact.Destroyed == 1 && set.Dash.Destroyed == 1 && set.Slam.Destroyed == 1 && set.Errors.Count == 1,
        "销毁链中断或非法重入");
});
            Check("非激活出生有效范围覆盖后续组件且在启动返回时关闭", () =>
{
    var calls = new List<string>();
    var errors = new List<Exception>();
    var combat = new Component
    {
        Name = "combat",
        Order = -100,
        Calls = calls
    };
    var view = new Component
    {
        Name = "view",
        Order = -80,
        Calls = calls
    };
    var skill = new Component
    {
        Name = "skill",
        Order = 10,
        Calls = calls
    };
    using var scope = new ActorComponentScope(new[]
    {
        skill,
        view,
        combat
    }, errors.Add);
    bool nativeActive = false;
    Func<bool> validBirth = () => scope.IsRunning(combat) && (nativeActive || scope.IsStarting);
    combat.Begin = view.Begin = skill.Begin = () => Need(validBirth(), "池激活前的依赖组件无法使用出生");
    combat.End = () => Need(!validBirth(), "关闭出生时仍被视为有效");
    Need(scope.Start(new Context()), "出生批次未完成");
    Need(!scope.IsStarting && !validBirth(), "初始化范围泄露到未激活阶段");
    nativeActive = true;
    Need(validBirth(), "激活后没有恢复正常有效性");
    scope.Stop(ActorComponentStopReason.Retired);
    Need(!validBirth() && errors.Count == 0, "旧出生仍有效");
});
            Check("技能与表现先解绑，战斗出生最后释放", () =>
{
    var calls = new List<string>();
    var errors = new List<Exception>();
    var combat = new Component
    {
        Name = "combat",
        Order = -100,
        Calls = calls
    };
    var view = new Component
    {
        Name = "view",
        Order = -80,
        Calls = calls
    };
    var feedback = new Component
    {
        Name = "feedback",
        Order = -70,
        Calls = calls
    };
    var skill = new Component
    {
        Name = "skill",
        Order = 0,
        Calls = calls
    };
    using var scope = new ActorComponentScope(new[]
    {
        feedback,
        skill,
        view,
        combat
    }, errors.Add);
    skill.End = view.End = feedback.End = () => Need(scope.IsRunning(combat), "依赖组件清理前出生已释放");
    scope.Start(new Context());
    calls.Clear();
    scope.Stop(ActorComponentStopReason.Disabled);
    Need(string.Join(",", calls) == "skill.stop,feedback.stop,view.stop,combat.stop" && errors.Count == 0,
        "伤害表现、姿态和出生清理顺序错误");
});
            Check("表现启动失败同样回滚出生并关闭初始化范围", () =>
{
    var calls = new List<string>();
    var errors = new List<Exception>();
    var combat = new Component
    {
        Name = "combat",
        Order = -100,
        Calls = calls
    };
    var view = new Component
    {
        Name = "view",
        Order = -80,
        Calls = calls
    };
    var skill = new Component
    {
        Name = "skill",
        Order = 0,
        Calls = calls
    };
    using var scope = new ActorComponentScope(new[]
    {
        view,
        skill,
        combat
    }, errors.Add);
    view.Begin = () => throw new InvalidOperationException("view failed");
    Throws<InvalidOperationException>(() => scope.Start(new Context()));
    Need(!scope.IsStarting && !scope.IsRunning(combat) && combat.Stopped == 1 && view.Stopped == 1 && skill.Started == 0,
        "部分表现失败后仍残留出生或后续技能");
});
            Console.WriteLine("PASS TOTAL " + _passed);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
