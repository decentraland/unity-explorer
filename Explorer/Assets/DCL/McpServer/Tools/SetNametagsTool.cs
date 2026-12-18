using Cysharp.Threading.Tasks;
using DCL.McpServer.Core;
using DCL.McpServer.Utils;
using DCL.Nametags;
using Newtonsoft.Json.Linq;
using System.Threading;

namespace DCL.McpServer.Tools
{
    /// <summary>
    ///     Shows or hides the avatar nametags by writing <see cref="NametagsData.showNameTags" />, the flag the user's
    ///     nametag shortcut (N) toggles. Absolute (not a toggle) so repeated calls are idempotent.
    /// </summary>
    public class SetNametagsTool : McpTool
    {
        private readonly NametagsData nametagsData;

        public override string Name => "set_nametags";

        public override string Description =>
            "Show or hide the avatar nametags, like a user pressing the nametag key (N). Sets the state absolutely rather than toggling it. "
            + "Hide them for clean screenshots. Hiding also removes scene AvatarNametag plates and stops new chat bubbles over avatars, "
            + "so keep nametags visible while testing either. Returns the new and the previous state.";

        protected override McpJsonSchema DescribeInput(McpJsonSchema schema) =>
            schema.Boolean("visible", "true shows the nametags, false hides them.", isRequired: true);

        public override McpToolAnnotations Annotations => McpToolAnnotations.Mutating(destructive: false, idempotent: true);

        public SetNametagsTool(NametagsData nametagsData)
        {
            this.nametagsData = nametagsData;
        }

        public override UniTask<McpToolResult> ExecuteAsync(JObject arguments, CancellationToken ct)
        {
            if (arguments["visible"]?.Type != JTokenType.Boolean)
                return UniTask.FromResult(McpToolResult.Error("'visible' is required and must be a boolean."));

            bool visible = arguments.GetBool("visible", false);
            bool previous = nametagsData.showNameTags;
            nametagsData.showNameTags = visible;

            return UniTask.FromResult(McpToolResult.Json(new JObject
            {
                ["visible"] = visible,
                ["previousVisible"] = previous,
            }));
        }
    }
}
