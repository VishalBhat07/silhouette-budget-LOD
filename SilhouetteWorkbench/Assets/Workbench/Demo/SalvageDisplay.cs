using UnityEngine;

namespace Workbench.Demo
{
    static class SalvageDisplay
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void OpenFullscreenWindow()
        {
            if (Application.platform != RuntimePlatform.LinuxPlayer || Application.productName != "Orbital Salvage")
                return;

            var display = Screen.mainWindowDisplayInfo;
            int width = display.width > 0 ? display.width : Screen.currentResolution.width;
            int height = display.height > 0 ? display.height : Screen.currentResolution.height;
            if (width > 0 && height > 0)
                Screen.SetResolution(width, height, FullScreenMode.FullScreenWindow);
        }
    }
}
