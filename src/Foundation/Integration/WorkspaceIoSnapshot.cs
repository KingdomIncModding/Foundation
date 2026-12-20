using System;
using System.Collections.Generic;
using Assets.Source.Flow;

namespace KingdomFoundation.Api
{
    internal sealed class WorkspaceIoSnapshot
    {
        private readonly WorkspaceListSnapshot<FlowInput, WorkspacePort> inputs;
        private readonly WorkspaceListSnapshot<FlowOutput, WorkspacePort> outputs;
        private IReadOnlyList<WorkspacePort> lastInputs, lastOutputs, snapshot;

        internal WorkspaceIoSnapshot(FlowElement element)
        {
            inputs = new WorkspaceListSnapshot<FlowInput, WorkspacePort>(element.Inputs, WorkspacePort.Wrap);
            outputs = new WorkspaceListSnapshot<FlowOutput, WorkspacePort>(element.Outputs, WorkspacePort.Wrap);
        }

        internal IReadOnlyList<WorkspacePort> Read()
        {
            var currentInputs = inputs.Read();
            var currentOutputs = outputs.Read();
            if (ReferenceEquals(lastInputs, currentInputs) && ReferenceEquals(lastOutputs, currentOutputs)) return snapshot;
            var values = new WorkspacePort[currentInputs.Count + currentOutputs.Count];
            for (int i = 0; i < currentInputs.Count; i++) values[i] = currentInputs[i];
            for (int i = 0; i < currentOutputs.Count; i++) values[currentInputs.Count + i] = currentOutputs[i];
            lastInputs = currentInputs; lastOutputs = currentOutputs;
            return snapshot = Array.AsReadOnly(values);
        }
    }
}
