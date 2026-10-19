using QFramework;

namespace ATFramework.Application
{
    public readonly struct ApplicationReadyEvent { }

    public sealed class CompleteApplicationStartupCommand : AbstractCommand
    {
        protected override void OnExecute()
        {
            var model = this.GetModel<IApplicationModel>();
            if (model.IsReady) return;

            model.IsReady = true;
            this.SendEvent<ApplicationReadyEvent>();
        }
    }

    public sealed class IsApplicationReadyQuery : AbstractQuery<bool>
    {
        protected override bool OnDo() => this.GetModel<IApplicationModel>().IsReady;
    }
}
