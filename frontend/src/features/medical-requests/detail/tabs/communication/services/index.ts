import { apiMessageFilesService, type MessageFilesService } from './messageFilesService.ts'
import { apiMessagesService, type MessagesService } from './messagesService.ts'
import { apiNoteItemsService, type NoteItemsService } from './noteItemsService.ts'
import { apiNotificationsService, type NotificationsService } from './notificationsService.ts'
import { apiOutgoingUpdatesService, type OutgoingUpdatesService } from './outgoingUpdatesService.ts'
import { apiPeopleService, type PeopleService } from './peopleService.ts'
import { apiThreadsService, type ThreadsService } from './threadsService.ts'

/** Everything the Notes & Communication tab calls, so a test or a demo can swap the API for mocks in one place. */
export type CommunicationServices = {
  threads: ThreadsService
  messages: MessagesService
  noteItems: NoteItemsService
  notifications: NotificationsService
  outgoing: OutgoingUpdatesService
  people: PeopleService
  files: MessageFilesService
}

export const apiCommunicationServices: CommunicationServices = {
  threads: apiThreadsService,
  messages: apiMessagesService,
  noteItems: apiNoteItemsService,
  notifications: apiNotificationsService,
  outgoing: apiOutgoingUpdatesService,
  people: apiPeopleService,
  files: apiMessageFilesService,
}

// TODO(pdf): a server-side communication log (`GET /{id}/communication-log.pdf`) stays postponed (B10); the footer prints the tab.
