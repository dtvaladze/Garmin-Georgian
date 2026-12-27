using GarminStage.Core;

namespace GarminStage;

public static class StagingWatch
{
    public static IStagingWatch Open(string id, StageTarget target) => new WpdStagingWatch(id,target);
}
