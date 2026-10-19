using QFramework;

namespace ATFramework.Application
{
    public interface IApplicationModel : IModel
    {
        bool IsReady { get; set; }
    }

    internal sealed class ApplicationModel : AbstractModel, IApplicationModel
    {
        public bool IsReady { get; set; }

        protected override void OnInit()
        {
            IsReady = false;
        }

        protected override void OnDeinit()
        {
            IsReady = false;
        }
    }
}
