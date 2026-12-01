// D-143: who in Legal a contract or Variation goes to when it's sent to Legal and nobody in Legal has it yet.
import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api } from '@/lib/api'
import { Select } from './form'
import { Field } from './ui'

type DefaultLegal = { personId: number | null; legal: { id: number; name: string }[] }

/**
 * D-143: who in Legal it goes to, when nobody in Legal has it yet. Starts on the default Legal person an admin chose (or Anyone in
 * Legal); the owner can pick someone else. Gives the person's id, or null for Anyone in Legal.
 */
export function useLegalChoice(enabled: boolean) {
  const info = useQuery({ queryKey: ['default-legal'], queryFn: () => api.get<DefaultLegal>('/api/settings/default-legal'), enabled })
  const [picked, setPicked] = useState<number | null | undefined>(undefined)
  const personId = picked === undefined ? (info.data?.personId ?? null) : picked
  const name = info.data?.legal.find((p) => p.id === personId)?.name ?? null
  const field = enabled ? (
    <Field label="Goes to" help={name ? `Only ${name} gets an email. Choose Anyone in Legal to email everyone in Legal.` : 'Everyone in Legal gets an email; one of them picks it up.'}>
      {(p) => (
        <Select {...p} value={personId ?? ''} onChange={(e) => setPicked(e.target.value === '' ? null : Number(e.target.value))}>
          <option value="">Anyone in Legal</option>
          {(info.data?.legal ?? []).map((o) => (
            <option key={o.id} value={o.id}>
              {o.name}
            </option>
          ))}
        </Select>
      )}
    </Field>
  ) : null
  return { personId: enabled ? personId : null, field }
}
