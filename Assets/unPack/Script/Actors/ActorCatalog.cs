using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ATFramework.Actors
{
    /// <summary>复制容器并按稳定 ID 排序的冻结模板目录；实例共享不可变模板，不共享运行状态。</summary>
    public sealed class ActorCatalog
    {
        /// <summary>按区分大小写的稳定 ID 查询，外部不可修改索引。</summary>
        private readonly IReadOnlyDictionary<string, ActorTemplate> _templates;

        /// <summary>按 ID 排序的只读模板列表，供编辑器与装配器稳定枚举。</summary>
        public IReadOnlyList<ActorTemplate> Templates { get; }

        /// <summary>校验空记录和重复 ID，并复制输入容器。</summary>
        public ActorCatalog(IEnumerable<ActorTemplate> templates)
        {
            if (templates == null)
            {
                throw new ArgumentNullException(nameof(templates));
            }

            var index = new Dictionary<string, ActorTemplate>(StringComparer.Ordinal);
            foreach (var template in templates)
            {
                if (template == null || index.ContainsKey(template.Id))
                {
                    throw new ArgumentException("Actor 模板为空或稳定 ID 重复", nameof(templates));
                }

                index.Add(template.Id, template);
            }

            var ordered = new List<ActorTemplate>(index.Values);
            ordered.Sort((left, right) => StringComparer.Ordinal.Compare(left.Id, right.Id));
            Templates = new ReadOnlyCollection<ActorTemplate>(ordered);
            _templates = new ReadOnlyDictionary<string, ActorTemplate>(index);
        }

        /// <summary>精确取得模板，缺失时报告明确配置错误。</summary>
        public ActorTemplate Get(string templateId)
        {
            if (templateId == null || !_templates.TryGetValue(templateId, out var template))
            {
                throw new KeyNotFoundException("Actor 模板不存在：" + templateId);
            }

            return template;
        }

        /// <summary>无异常地探测可选模板，不回落到其他角色。</summary>
        public bool TryGet(string templateId, out ActorTemplate template)
        {
            template = null;
            return templateId != null && _templates.TryGetValue(templateId, out template);
        }
    }
}
