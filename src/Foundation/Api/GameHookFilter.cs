namespace KingdomFoundation.Api
{
    /// <summary>Stable research or port-parent identifiers used to skip unrelated hot-path queries before capture.</summary>
    public sealed class GameHookFilter
    {
        public string SubjectId {get;}
        public string ArgumentId {get;}
        public string ParentTypeId {get; private set;}
        public GameHookFilter(string subjectId=null,string argumentId=null){SubjectId=subjectId;ArgumentId=argumentId;}
        /// <summary>Match native port hooks by the parent's stable building type ID before invocation capture.</summary>
        public static GameHookFilter ForPortParent(string typeId)
        {
            if (string.IsNullOrWhiteSpace(typeId)) throw new System.ArgumentException("A building type identifier is required.", nameof(typeId));
            return new GameHookFilter { ParentTypeId = typeId };
        }
    }
}
