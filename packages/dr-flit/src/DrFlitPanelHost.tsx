"use client";

/** Chunk diferido de DR. FLIT: estado del chat + panel. Lo monta `DrFlitAssistant` al abrir. */
import { useMemo } from "react";
import type { DrFlitAssistantProps } from "./contracts";
import type { DrFlitAssistantExtras } from "./DrFlitAssistant";
import { DrFlitChatPanel } from "./DrFlitChatPanel";
import { createDrFlitHttpClient } from "./http";
import { useDrFlitChat } from "./useDrFlitChat";

export function DrFlitPanelHost({
  open,
  panelId,
  onClose,
  ...props
}: DrFlitAssistantProps & DrFlitAssistantExtras & { open: boolean; panelId: string; onClose: () => void }) {
  // Las apps suelen pasar un objeto literal: el cliente se crea una vez por base.
  const http = useMemo(() => createDrFlitHttpClient(props.http), [props.http.baseUrl]); // eslint-disable-line react-hooks/exhaustive-deps
  const chat = useDrFlitChat({
    identity: props.identity,
    http,
    capabilities: props.capabilities,
    manual: props.manual,
    routeScope: props.routeScope,
    open,
    navigate: props.navigate,
    resolveAffectedModule: props.resolveAffectedModule,
  });

  return (
    <DrFlitChatPanel
      open={open}
      panelId={panelId}
      state={chat.state}
      capabilities={chat.capabilities}
      registry={chat.registry}
      normativa={chat.menuNormativa}
      hasManual={chat.hasManual}
      composerExample={props.composerExample}
      onClose={onClose}
      onEndChat={chat.endChat}
      onSelectCapability={chat.selectCapability}
      onSelectHelpOption={chat.selectHelpOption}
      onSelectBranch={chat.selectBranch}
      onBackToSearch={chat.backToSearch}
      onSend={chat.sendText}
      onNavigate={chat.navigate}
      onOpenSupportCase={chat.openSupportCase}
      onUpdateSupportDraft={chat.updateSupportDraft}
      onContinueSupportCase={chat.continueSupportCase}
      onCancelSupportCase={chat.cancelSupportCase}
      onAttachSupportFile={chat.attachSupportFile}
      onSubmitSupportCase={chat.submitSupportCase}
      onEditSupportCase={chat.editSupportCase}
      onAcceptConsent={() => void chat.acceptConsent()}
      onDeclineConsent={chat.declineConsent}
      consentBusy={chat.consentBusy}
      panelRef={chat.panelRef}
      closeButtonRef={chat.closeButtonRef}
      inputRef={chat.inputRef}
    />
  );
}
