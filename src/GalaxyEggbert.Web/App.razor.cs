using System;
using System.Threading.Tasks;
using GalaxyEggbert.Game;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace GalaxyEggbert.Web;

/// <summary>The page: gets the game's files, waits for the player's click (a page may not make a sound before it), then plays.</summary>
public partial class App : ComponentBase
{
    private GalaxyEggbertGame? game_;

    [Inject] private IJSRuntime Js { get; set; } = null!;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        try
        {
            await WebStart.Prepare();
            await Js.InvokeVoidAsync("startFrames", DotNetObjectReference.Create(this));
        }
        catch (Exception error)
        {
            Page.Failed(error.ToString());
        }
    }

    /// <summary>A frame, from the page's requestAnimationFrame; false when the game has failed.</summary>
    [JSInvokable]
    public bool Frame()
    {
        try
        {
            if (game_ == null)
            {
                game_ = WebStart.MakeGame();
                game_.Run(); // comes back at once here
            }
            game_.Tick();
            WebStart.AfterFrame();
            return true;
        }
        catch (Exception error)
        {
            Page.Failed(error.ToString());
            return false;
        }
    }

    [JSInvokable]
    public void Hidden() => WebStart.SaveNow();
}
