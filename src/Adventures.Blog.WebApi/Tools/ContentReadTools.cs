using Microsoft.Extensions.AI;
using Adventures.Tools;

namespace Adventures.Blog.WebApi;

/// <summary>The read-only content surface (<see cref="ContentReadController"/>) described as tools: list and read every post and page, drafts included. Scope <c>content.read</c>; nothing here writes.</summary>
public static class ContentReadTools
{
    public const string Scope = ContentReadController.RequiredScope;

    private const string ListSchema = """
        { "type": "object", "properties": {
            "status": { "type": "string", "description": "draft, published or all (default all)." },
            "since": { "type": "string", "description": "Only items dated at or after this ISO 8601 time." },
            "max": { "type": "integer", "description": "How many (1-200, default 50), newest first." } } }
        """;

    public static IReadOnlyList<AIFunction> All { get; } =
    [
        new AppTool("list_posts", "Every post, drafts included, newest first (id, title, slug, whether published, author, date; never the body). Narrow it with status, since and max.", ListSchema, Scope, "GET", "api/content/posts"),
        new AppTool(
            "get_post",
            "One post in full by its id or slug: body, its format (Markdown or Html), description, categories, tags, and whether it is a revision. Read-only.",
            """{ "type": "object", "properties": { "key": { "type": "string", "description": "The post id or slug." } }, "required": ["key"] }""",
            Scope, "GET", "api/content/posts/{key}"),
        new AppTool("list_pages", "Every page, drafts included, newest first (id, title, slug, whether published, author, date; never the body). Narrow it with status, since and max.", ListSchema, Scope, "GET", "api/content/pages"),
        new AppTool(
            "get_page",
            "One page in full by its id or slug: body, its format (Markdown or Html) and description. Read-only.",
            """{ "type": "object", "properties": { "key": { "type": "string", "description": "The page id or slug." } }, "required": ["key"] }""",
            Scope, "GET", "api/content/pages/{key}"),
    ];
}
