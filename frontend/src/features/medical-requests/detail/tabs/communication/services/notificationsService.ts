import { requestJson } from '../../../../services/http.ts'
import type { Notification, SystemNotification } from '../types.ts'
import { API_BASE } from './shared.ts'

/**
 * The viewer's mentions and notifications about the request (B5), and the request's System Notifications (B9): both
 * need ViewCommunication. Marking a notification read is idempotent and only for one's own.
 */
export interface NotificationsService {
  mine(requestId: number, signal?: AbortSignal): Promise<Notification[]>
  markRead(notificationId: number): Promise<void>
  system(requestId: number, signal?: AbortSignal): Promise<SystemNotification[]>
}

export const apiNotificationsService: NotificationsService = {
  mine: (requestId, signal) => requestJson<Notification[]>('/me/notifications', { base: API_BASE, signal, query: { requestId } }),
  markRead: async (notificationId) => {
    await requestJson<unknown>(`/me/notifications/${notificationId}/read`, { base: API_BASE, method: 'POST' })
  },
  system: (requestId, signal) => requestJson<SystemNotification[]>(`/medical-requests/${requestId}/system-notifications`, { base: API_BASE, signal }),
}
