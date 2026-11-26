namespace Fomoxa.Unity
{
    public delegate bool NetworkOwnerSampleFilter(in NetworkTransformSample accepted, in NetworkTransformSample incoming, uint ticks);
}
