using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Nilo.Web.Pages;

public sealed class IndexModel(TaskService taskService) : PageModel
{
    public IReadOnlyList<TaskResponse> Tasks { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Tasks = await taskService.ListTasksAsync(cancellationToken);
    }
}
