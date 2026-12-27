namespace Kontraband.Physics.Tests;

public sealed class WheelPoseTests
{
    private const double TwoPi = 2 * Math.PI;

    // Uhol modulo 2π v intervale [0, 2π), aby prechod cez 2π nebol skok.
    private static double Wrap(double angle) => ((angle % TwoPi) + TwoPi) % TwoPi;

    [Fact]
    public void Pose_MatchesGeometry()
    {
        var v = TestCar.Create();
        TestCar.Run(v, 2.0);

        for (int i = 0; i < 4; i++)
        {
            var pose = v.GetWheelPose(i);
            double expectedCentreY = 0.2916 - v.GetWheel(i).NormalForce / 190000;
            double centreY = v.Position.Y + pose.LocalPosition.Y;
            Assert.True(Math.Abs(centreY - expectedCentreY) <= 0.001,
                $"koleso {i}: výška stredu {centreY:F4} m, očakávané {expectedCentreY:F4} m");
        }

        // Predné kolesá sú v smere −Z, zadné v smere +Z; stopa vpredu je 1.406 m, polovica 0.703 m.
        var poses = Enumerable.Range(0, 4).Select(i => v.GetWheelPose(i).LocalPosition).ToList();
        var front = poses.Where(p => p.Z < 0).ToList();
        var rear = poses.Where(p => p.Z > 0).ToList();
        Assert.Equal(2, front.Count);
        Assert.Equal(2, rear.Count);

        Assert.True(Math.Abs(front.Min(p => p.X) + 0.703) <= 0.001, $"ľavé predné x = {front.Min(p => p.X):F4}");
        Assert.True(Math.Abs(front.Max(p => p.X) - 0.703) <= 0.001, $"pravé predné x = {front.Max(p => p.X):F4}");
    }

    [Fact]
    public void Steer_InnerWheelTurnsMore()
    {
        var v = TestCar.Create();
        v.Inputs.Steer = 1;
        TestCar.Run(v, 0.1);

        var front = Enumerable.Range(0, 4).Select(i => v.GetWheelPose(i)).Where(p => p.LocalPosition.Z < 0).ToList();
        Assert.Equal(2, front.Count);
        var right = front.Single(p => p.LocalPosition.X > 0);
        var left = front.Single(p => p.LocalPosition.X < 0);

        Assert.True(left.SteerAngle > 0, $"ľavé koleso má uhol {left.SteerAngle:F4} rad");
        Assert.True(right.SteerAngle > left.SteerAngle,
            $"pravé {right.SteerAngle:F4} rad nie je väčšie ako ľavé {left.SteerAngle:F4} rad");
    }

    [Fact]
    public void Spin_GrowsForward()
    {
        var v = TestCar.Create();
        v.SetForwardSpeed(10, 0);

        var before = Enumerable.Range(0, 4).Select(i => v.GetWheelPose(i).SpinAngle).ToArray();
        TestCar.Run(v, 0.05);

        // 10 m/s · 0.05 s / polomer 0.2865 m ≈ 1.745 rad
        for (int i = 0; i < 4; i++)
        {
            double delta = Wrap(v.GetWheelPose(i).SpinAngle - before[i]);
            Assert.InRange(delta, 1.745 * 0.97, 1.745 * 1.03);
        }
    }

    [Fact]
    public void Spin_HoldsAtStandstill()
    {
        var v = TestCar.Create();
        var before = Enumerable.Range(0, 4).Select(i => v.GetWheelPose(i).SpinAngle).ToArray();
        TestCar.Run(v, 0.5);

        for (int i = 0; i < 4; i++)
        {
            double delta = Wrap(v.GetWheelPose(i).SpinAngle - before[i]);
            double distanceToZero = Math.Min(delta, TwoPi - delta);
            Assert.True(distanceToZero < 1e-3, $"koleso {i} sa na stojacom aute otočilo o {delta:G3} rad");
        }
    }
}
