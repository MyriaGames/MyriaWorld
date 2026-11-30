using Myria.Mono.Screens;
using Xunit;

namespace Myria.Mono.Tests;

/// <summary>Mouse-wheel zoom: the default distance is the farthest, the nearest is just behind the head.</summary>
public class CameraZoomTests
{
    [Fact]
    public void ScrollingUp_ZoomsIn_DownZoomsOut()
    {
        Assert.True(WorldScreen.ZoomTarget(WorldScreen.MaxCamDist, 120) < WorldScreen.MaxCamDist);
        Assert.True(WorldScreen.ZoomTarget(3f, -120) > 3f);
    }

    [Fact]
    public void Zoom_StaysBetweenMinAndMax()
    {
        Assert.Equal(WorldScreen.MaxCamDist, WorldScreen.ZoomTarget(WorldScreen.MaxCamDist, -1200));
        Assert.Equal(WorldScreen.MinCamDist, WorldScreen.ZoomTarget(WorldScreen.MaxCamDist, 120 * 50));
        Assert.True(WorldScreen.MinCamDist is > 0.5f and < 2f);
    }
}
