using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Nilo.Web.Pages.Tasks;

public sealed class DetailsModel(TaskService taskService) : PageModel
{
    private const int PageSize = 50;

    public TaskResponse? Task { get; private set; }

    public RunsPageResponse? Runs { get; private set; }

    public async Task<IActionResult> OnGetAsync(
        string name,
        int page = 1,
        CancellationToken cancellationToken = default)
    {
        TaskResponse? task = await taskService.GetTaskAsync(name, cancellationToken);
        if (task is null)
        {
            return NotFound();
        }

        Task = task;
        Runs = await taskService.GetRunsAsync(name, page, PageSize, cancellationToken);
        return Page();
    }
}
